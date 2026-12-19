using System.Reflection;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Fastshare.Core;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Fastshare.Api;

/// <summary>
/// Katalog filmů pro rodinu: jednoduchá stránka bez přihlášení (seznam, hledání, filtry, řazení).
/// Přehrává se dál v Jellyfinu — stránka jen pomůže vybrat. Zapíná se v Nastavení (výchozí vypnuto);
/// kdo ji uvidí, určuje přístup k Jellyfinu (NPM seznam), stejně jako u přehrávání.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("Plugins/Fastshare/Katalog")]
public class KatalogController : ControllerBase
{
    private static readonly object CacheLock = new();
    private static (DateTime At, object Data)? _cache;

    private readonly ILibraryManager _library;
    private readonly IMediaSourceManager _media;

    public KatalogController(ILibraryManager library, IMediaSourceManager media)
    {
        _library = library;
        _media = media;
    }

    private static bool Enabled => Plugin.Instance?.Configuration.CatalogEnabled == true;

    [HttpGet]
    public ActionResult Page()
    {
        if (!Enabled)
        {
            return NotFound();
        }

        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Jellyfin.Plugin.Fastshare.Configuration.katalog.html");
        if (s == null)
        {
            return NotFound();
        }

        using var r = new StreamReader(s);
        Response.Headers["Cache-Control"] = "no-cache";
        return Content(r.ReadToEnd(), "text/html; charset=utf-8");
    }

    [HttpGet("Data")]
    [Produces("application/json")]
    public ActionResult Data()
    {
        if (!Enabled)
        {
            return NotFound();
        }

        (DateTime At, object Data)? c;
        lock (CacheLock)
        {
            c = _cache;
        }

        if (c == null || DateTime.UtcNow - c.Value.At > TimeSpan.FromMinutes(10))
        {
            c = (DateTime.UtcNow, Build());
            lock (CacheLock)
            {
                _cache = c;
            }
        }

        // Nastavení se čte živě, seznam filmů je z mezipaměti (10 min).
        return Ok(new { generatedUtc = c.Value.At, jellyfinUrl = Plugin.Instance?.Configuration.CatalogJellyfinUrl, films = c.Value.Data });
    }

    private object Build()
    {
        var movies = _library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie],
            Recursive = true,
            IsVirtualItem = false,
        });

        // Víc verzí jednoho filmu (samostatné položky se stejným TMDb) = jedna karta.
        var groups = new Dictionary<string, KatalogFilm>(StringComparer.Ordinal);
        foreach (var item in movies)
        {
            var tmdb = item.GetProviderId(MediaBrowser.Model.Entities.MetadataProvider.Tmdb);
            var key = !string.IsNullOrEmpty(tmdb) ? "t" + tmdb : "n" + (item.Name ?? string.Empty).ToLowerInvariant() + "|" + item.ProductionYear;
            var streams = _media.GetMediaStreams(item.Id);
            var audio = streams.Where(x => x.Type == MediaStreamType.Audio).Select(x => LangVariant.Normalize(x.Language)).OfType<string>().ToList();
            var subs = streams.Where(x => x.Type == MediaStreamType.Subtitle).Select(x => LangVariant.Normalize(x.Language)).OfType<string>().ToList();
            if ((audio.Count == 0 || subs.Count == 0) && !string.IsNullOrEmpty(item.Path))
            {
                // Starší soubory jazyk ve stopách nemají → jako kontrola knihovny: z názvu souboru („… CZ dabing.mkv").
                var named = new FsFile { FileName = Path.GetFileName(item.Path) };
                FileNameParser.Fill(named);
                if (audio.Count == 0)
                {
                    audio = named.AudioLangs.Select(LangVariant.Normalize).OfType<string>().ToList();
                }

                if (subs.Count == 0)
                {
                    subs = named.SubtitleLangs.Select(LangVariant.Normalize).OfType<string>().ToList();
                }
            }

            var video = streams.FirstOrDefault(x => x.Type == MediaStreamType.Video);
            var quality = LibraryFiles.QualityOf(video?.Width ?? 0, video?.Height ?? 0);

            if (!groups.TryGetValue(key, out var f))
            {
                var people = _library.GetPeople(item);
                f = new KatalogFilm
                {
                    Id = item.Id.ToString("N"),
                    Name = item.Name ?? string.Empty,
                    Original = string.Equals(item.OriginalTitle, item.Name, StringComparison.OrdinalIgnoreCase) ? null : item.OriginalTitle,
                    Year = item.ProductionYear,
                    Genres = item.Genres?.ToList() ?? new List<string>(),
                    Rating = item.CommunityRating is > 0 ? Math.Round(item.CommunityRating.Value, 1) : null,
                    Age = item.OfficialRating,
                    Minutes = item.RunTimeTicks is > 0 ? (int)(item.RunTimeTicks.Value / TimeSpan.TicksPerMinute) : null,
                    Overview = item.Overview,
                    Added = item.DateCreated,
                    Poster = item.HasImage(ImageType.Primary),
                    Directors = people.Where(p => p.Type == PersonKind.Director).Select(p => p.Name).Take(3).ToList(),
                    Actors = people.Where(p => p.Type == PersonKind.Actor).Select(p => p.Name).Take(8).ToList(),
                };
                groups[key] = f;
            }
            else if (item.DateCreated > f.Added)
            {
                f.Added = item.DateCreated;
            }

            f.Audio.UnionWith(audio);
            f.Subs.UnionWith(subs);
            if (quality != null)
            {
                f.Qualities.Add(quality);
            }
        }

        return groups.Values.OrderBy(x => x.Name, StringComparer.Create(new System.Globalization.CultureInfo("cs-CZ"), true)).Select(f => new
            {
                id = f.Id,
                name = f.Name,
                original = f.Original,
                year = f.Year,
                genres = f.Genres,
                rating = f.Rating,
                age = f.Age,
                minutes = f.Minutes,
                overview = f.Overview,
                added = f.Added,
                poster = f.Poster,
                directors = f.Directors,
                actors = f.Actors,
                audio = f.Audio.OrderBy(x => x).ToList(),
                subs = f.Subs.OrderBy(x => x).ToList(),
                quality = BestQuality(f.Qualities),
            }).ToList();
    }

    private static readonly string[] QualityOrder = ["4K", "1080p", "720p", "SD"];

    private static string? BestQuality(HashSet<string> q) => QualityOrder.FirstOrDefault(q.Contains);

    private sealed class KatalogFilm
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string? Original { get; set; }

        public int? Year { get; set; }

        public List<string> Genres { get; set; } = new();

        public double? Rating { get; set; }

        public string? Age { get; set; }

        public int? Minutes { get; set; }

        public string? Overview { get; set; }

        public DateTime Added { get; set; }

        public bool Poster { get; set; }

        public List<string> Directors { get; set; } = new();

        public List<string> Actors { get; set; } = new();

        public HashSet<string> Audio { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Subs { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Qualities { get; } = new(StringComparer.Ordinal);
    }
}
