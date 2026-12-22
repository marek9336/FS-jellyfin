using Jellyfin.Plugin.Fastshare.Core;
using Xunit;

namespace Jellyfin.Plugin.Fastshare.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fs-lib-" + Guid.NewGuid());

    private string Lib => Path.Combine(_root, "Filmy");

    [Fact]
    public void BestVersionAlenka404Over360()
    {
        // skutečné verze z knihovny (21. 10. 2026)
        var v360 = new LibraryVersion { Path = "a.avi", Width = 640, Height = 340, SizeBytes = 1080L << 20, Quality = LibraryFiles.QualityOf(640, 340) };
        var v404 = new LibraryVersion { Path = "b.avi", Width = 720, Height = 384, SizeBytes = 1431L << 20, Quality = LibraryFiles.QualityOf(720, 384) };
        Assert.Equal("SD", v360.Quality);
        Assert.Equal("SD", v404.Quality);
        Assert.Equal("b.avi", LibraryFiles.BestFirst([v360, v404])[0].Path);
    }

    [Fact]
    public void QualityBeatsResolutionAndSize()
    {
        var hd = new LibraryVersion { Path = "hd", Width = 1920, Height = 800, SizeBytes = 1L << 30, Quality = LibraryFiles.QualityOf(1920, 800) };
        var sd = new LibraryVersion { Path = "sd", Width = 720, Height = 576, SizeBytes = 4L << 30, Quality = LibraryFiles.QualityOf(720, 576) };
        Assert.Equal("1080p", hd.Quality);
        Assert.Equal("hd", LibraryFiles.BestFirst([sd, hd])[0].Path);
    }

    [Fact]
    public void DeleteVideoWithSidecarsAndEmptyFolder()
    {
        var dir = Path.Combine(Lib, "Alenka (2016)");
        Directory.CreateDirectory(dir);
        var a = Path.Combine(dir, "Alenka 360p.avi");
        var b = Path.Combine(dir, "Alenka 404p.avi");
        File.WriteAllText(a, "x");
        File.WriteAllText(Path.Combine(dir, "Alenka 360p.cs.srt"), "x");
        File.WriteAllText(b, "x");
        File.WriteAllText(Path.Combine(dir, "Alenka 404p.srt"), "x");
        File.WriteAllText(Path.Combine(dir, "poster.jpg"), "x");

        var deleted = LibraryFiles.DeleteVideo(a, [Lib]);
        Assert.Equal(2, deleted.Count); // video + jeho titulky
        Assert.True(File.Exists(b));
        Assert.True(File.Exists(Path.Combine(dir, "Alenka 404p.srt")));
        Assert.True(File.Exists(Path.Combine(dir, "poster.jpg")));

        // poslední video ve složce → pryč i složka filmu (plakát apod.)
        LibraryFiles.DeleteVideo(b, [Lib]);
        Assert.False(Directory.Exists(dir));
        Assert.True(Directory.Exists(Lib)); // knihovna sama zůstane
    }

    [Fact]
    public void NeverDeletesLibraryRootOrOutside()
    {
        Directory.CreateDirectory(Lib);
        var inRoot = Path.Combine(Lib, "Film.avi");
        File.WriteAllText(inRoot, "x");
        LibraryFiles.DeleteVideo(inRoot, [Lib]);
        Assert.True(Directory.Exists(Lib)); // video přímo v knihovně: složka knihovny zůstane

        var outside = Path.Combine(_root, "jinde.avi");
        File.WriteAllText(outside, "x");
        Assert.Throws<InvalidOperationException>(() => LibraryFiles.DeleteVideo(outside, [Lib]));
        Assert.Throws<InvalidOperationException>(() => LibraryFiles.DeleteVideo(Path.Combine(Lib, "..", "jinde.avi"), [Lib]));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void RejectedSuggestionSurvivesRescan()
    {
        var store = new SuggestionStore(Path.Combine(_root, "s.json"), _ => { });
        store.Merge([new Suggestion { Id = "up:1", Kind = "upgrade", Title = "A" }, new Suggestion { Id = "dup:2", Kind = "duplicate", Title = "B" }], ["upgrade", "duplicate"]);
        store.Update("up:1", s => s.Status = "rejected");

        // další kontrola najde obojí znovu + duplicita B už neexistuje
        store.Merge([new Suggestion { Id = "up:1", Kind = "upgrade", Title = "A2" }], ["upgrade", "duplicate"]);
        var all = store.GetAll();
        Assert.Single(all);
        Assert.Equal("rejected", all[0].Status);
        Assert.Equal("A", all[0].Title); // rozhodnutý návrh se nepřepíše

        // a přežije restart (soubor)
        var again = new SuggestionStore(Path.Combine(_root, "s.json"), _ => { });
        Assert.Equal("rejected", again.Get("up:1")!.Status);
    }

    [Fact]
    public void DoneEpisodeReopensWhenNewMismatchedFileAppears()
    {
        var store = new SuggestionStore(Path.Combine(_root, "r.json"), _ => { });
        LibraryVersion V(string p, string? suspect = null) => new() { Path = p, Suspect = suspect };
        store.Merge([new Suggestion { Id = "ep:1", Kind = "episode", Title = "B", Versions = [V("/s/a.avi"), V("/s/b.avi", "podle názvu…")] }], ["episode"]);
        store.Update("ep:1", s => { s.Status = "done"; s.Versions = [V("/s/a.avi")]; }); // „Zařadit jako" b.avi přesunulo

        // stejné soubory → zůstane vyřízený
        store.Merge([new Suggestion { Id = "ep:1", Kind = "episode", Title = "B", Versions = [V("/s/a.avi")] }], ["episode"]);
        Assert.Equal("done", store.Get("ep:1")!.Status);

        // přesunutý soubor Jellyfin zase čísluje jako tenhle díl → návrh se vrátí
        store.Merge([new Suggestion { Id = "ep:1", Kind = "episode", Title = "B", Versions = [V("/s/a.avi"), V("/s/1.Serie/Season 05/b.avi", "podle názvu…")] }], ["episode"]);
        Assert.Equal("new", store.Get("ep:1")!.Status);

        // odmítnutý zůstane odmítnutý
        store.Update("ep:1", s => s.Status = "rejected");
        store.Merge([new Suggestion { Id = "ep:1", Kind = "episode", Title = "B", Versions = [V("/s/c.avi", "podle názvu…")] }], ["episode"]);
        Assert.Equal("rejected", store.Get("ep:1")!.Status);
    }

    [Fact]
    public void UpsertKeepsDecisionAndSurvivesInterruptedRun()
    {
        var store = new SuggestionStore(Path.Combine(_root, "u.json"), _ => { });
        store.Upsert(new Suggestion { Id = "up:1", Kind = "upgrade", Title = "A" });
        store.Update("up:1", s => s.Status = "rejected");
        store.Upsert(new Suggestion { Id = "up:1", Kind = "upgrade", Title = "A2" });
        store.Upsert(new Suggestion { Id = "up:2", Kind = "upgrade", Title = "B" });

        // přerušená kontrola (výpadek) slučuje jen identify+duplicate → návrhy lepších verzí zůstanou
        store.Merge([], ["identify", "duplicate"]);
        var all = store.GetAll();
        Assert.Equal(2, all.Count);
        Assert.Equal("rejected", all.Single(x => x.Id == "up:1").Status);
        Assert.Equal("A", all.Single(x => x.Id == "up:1").Title);
    }

    [Fact]
    public async Task SearchGateSpacesQueries()
    {
        Assert.Equal(TimeSpan.FromSeconds(180), new SearchGate(() => 20).Interval);
        // víc než 60/h se nepovolí (nálet ~45 dotazů za 5 min 22. 10.)
        Assert.Equal(TimeSpan.FromSeconds(60), new SearchGate(() => 7200).Interval);

        // 0 / prázdné pole = vypnuto, ne „bez stropu"
        var off = new SearchGate(() => 0);
        Assert.True(off.Paused);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => off.WaitAsync(cts.Token));
    }

    [Fact]
    public void DoubleExtensionNotInTitle()
    {
        var f = new FsFile { FileName = "Fontána-pre-Zuzanu-3.avi.avi" };
        FileNameParser.Fill(f);
        Assert.Equal("Fontána pre Zuzanu 3", f.Title);
    }

    // Skutečné případy z knihovny (22. 10. 2026)
    [Theory]
    [InlineData("/Filmy/Marvel/THOR/08. Thor The Dark World (2013).mkv", false)]
    [InlineData("/Filmy/Thor Temný svět.mkv", false)]
    [InlineData("/Filmy/Titanic (Katastrofický, Drama, USA, 1997).avi", true)]
    [InlineData("/Filmy/Chernobyl.S01E03.Open.Wide.O.Earth.CZ.avi", true)]
    public void MovieSuspectThor(string path, bool suspect)
    {
        var v = new LibraryVersion { Path = path };
        var why = LibraryFiles.MovieSuspect(v, "Thor: Temný svět", "Thor: The Dark World", 2013);
        Assert.Equal(suspect, why != null);
    }

    [Theory]
    [InlineData("/Serialy/červený trpaslík/Červený-trpaslík-05x01-Hololoď-(Holoship)-.Title2.avi", true)]
    [InlineData("/Serialy/červený trpaslík/Červený-trpaslík-01x02-Ozvěny-budoucnosti-(Future-Echoes).avi", false)]
    [InlineData("/Serialy/červený trpaslík/Season 01/Epizoda bez čísla.avi", false)]
    public void EpisodeSuspectRedDwarf(string path, bool suspect)
    {
        var v = new LibraryVersion { Path = path };
        Assert.Equal(suspect, LibraryFiles.EpisodeSuspect(v, 1, 2) != null);
        if (suspect)
        {
            Assert.Equal(5, v.FileSeason);
            Assert.Equal(1, v.FileEpisode);
        }
    }

    [Fact]
    public void SuspectAndLongerVersionsNotPreselected()
    {
        var best = new LibraryVersion { Path = "a", DurationSec = 7000 };
        var worseSame = new LibraryVersion { Path = "b", DurationSec = 7050 };
        var extended = new LibraryVersion { Path = "c", DurationSec = 8200 };
        var wrong = new LibraryVersion { Path = "d", DurationSec = 7000, Suspect = "jiný film" };
        var list = new List<LibraryVersion> { best, worseSame, extended, wrong };
        LibraryFiles.MarkLengths(list);
        Assert.Null(worseSame.LengthNote);
        Assert.Contains("delší", extended.LengthNote);
        Assert.Equal(["b"], LibraryFiles.DefaultDelete(list));
    }

    // Marek 22. 12. 2026: SD duplicity mazat hned, HD a výš jen ručně (pokud to nezvolí jinak)
    [Fact]
    public void AutoDeleteOnlyWorseUpToLimit()
    {
        LibraryVersion V(string p, string? q, int dur = 7000, string[]? audio = null, string[]? subs = null) => new()
        {
            Path = p, Quality = q, DurationSec = dur, AudioLangs = [.. audio ?? ["CZ"]], SubLangs = [.. subs ?? []],
        };
        var sd = LibraryFiles.AutoDeleteMaxLevel("SD", false);
        Assert.Equal(sd, LibraryFiles.AutoDeleteMaxLevel(null, false));
        Assert.Equal(int.MaxValue, LibraryFiles.AutoDeleteMaxLevel(null, true));
        Assert.Equal(0, LibraryFiles.AutoDeleteMaxLevel("off", true));

        var group = LibraryFiles.BestFirst([V("sd", "SD"), V("fhd", "1080p"), V("hd", "720p"), V("fhd2", "1080p", 7100)]);
        LibraryFiles.MarkLengths(group);
        Assert.Equal(["sd"], LibraryFiles.AutoDelete(group, sd));
        Assert.Equal(["hd", "sd"], LibraryFiles.AutoDelete(group, LibraryFiles.AutoDeleteMaxLevel("720p", false)).Order());
        Assert.Equal(["hd", "sd"], LibraryFiles.AutoDelete(group, LibraryFiles.AutoDeleteMaxLevel("1080p", false)).Order()); // stejná 1080p ne
        Assert.Equal(3, LibraryFiles.AutoDelete(group, int.MaxValue).Count);                                                 // „vždy" i stejnou
        Assert.Empty(LibraryFiles.AutoDelete(group, 0));

        // Neztratit jazyk: SD s CZ dabingem vedle 1080p jen anglicky zůstává; CZ titulky stačí v lepší ve zvuku
        Assert.Empty(LibraryFiles.AutoDelete(LibraryFiles.BestFirst([V("sd", "SD"), V("fhd", "1080p", audio: ["EN"])]), sd));
        Assert.Equal(["sd"], LibraryFiles.AutoDelete(LibraryFiles.BestFirst([V("sd", "SD", audio: ["EN"], subs: ["CZ"]), V("fhd", "1080p", audio: ["CZ", "EN"])]), sd));

        // Jiná délka, podezřelá verze, neznámá kvalita (DVD složka) — nikdy
        var longer = LibraryFiles.BestFirst([V("sd", "SD", 9000), V("fhd", "1080p")]);
        LibraryFiles.MarkLengths(longer);
        Assert.Empty(LibraryFiles.AutoDelete(longer, int.MaxValue));
        var suspect = V("sd", "SD");
        suspect.Suspect = "jiný film";
        Assert.Empty(LibraryFiles.AutoDelete(LibraryFiles.BestFirst([suspect, V("fhd", "1080p")]), int.MaxValue));
        var bestSuspect = V("fhd", "1080p");
        bestSuspect.Suspect = "jiný film";
        Assert.Empty(LibraryFiles.AutoDelete(LibraryFiles.BestFirst([V("sd", "SD"), bestSuspect]), int.MaxValue));
        Assert.Empty(LibraryFiles.AutoDelete(LibraryFiles.BestFirst([V("dvd", null), V("fhd", "1080p")]), int.MaxValue));
        Assert.Empty(LibraryFiles.AutoDelete(LibraryFiles.BestFirst([V("sd", "SD"), V("dvd", null)]), int.MaxValue));
    }

    [Fact]
    public void MoveEpisodeFromMoviesWithSubtitles()
    {
        var movies = Path.Combine(_root, "Filmy");
        var series = Path.Combine(_root, "Serialy");
        Directory.CreateDirectory(movies);
        var src = Path.Combine(movies, "Chernobyl.S01E03.Open.Wide.O.Earth.CZ.avi");
        File.WriteAllText(src, "x");
        File.WriteAllText(Path.Combine(movies, "Chernobyl.S01E03.Open.Wide.O.Earth.CZ.cs.srt"), "x");
        File.WriteAllText(Path.Combine(movies, "Jiny film.avi"), "x");

        var dest = Path.Combine(series, "Černobyl", "Season 01");
        var moved = LibraryFiles.MoveVideo(src, dest, "Černobyl - S01E03", [movies, series]);
        Assert.Equal(Path.Combine(dest, "Černobyl - S01E03.avi"), moved);
        Assert.True(File.Exists(Path.Combine(dest, "Černobyl - S01E03.cs.srt")));
        Assert.False(File.Exists(src));
        Assert.True(File.Exists(Path.Combine(movies, "Jiny film.avi")));
        Assert.Throws<InvalidOperationException>(() => LibraryFiles.MoveVideo(moved, Path.Combine(_root, "jinde"), null, [movies, series]));
    }

    // Skutečné případy z knihovny (22. 10. 2026): Jellyfin dal různé filmy série k jednomu TMDb
    [Fact]
    public void SequelNumbersInGroupDiffer()
    {
        var saw7 = new LibraryVersion { Path = "/Filmy/Saw/Saw 7; 3D (Horor; Krimi, Kanada; USA, 2010).avi" };
        var saw3 = new LibraryVersion { Path = "/Filmy/Saw 3.avi" };
        var group = new List<LibraryVersion> { saw7, saw3 };
        foreach (var v in group) v.Suspect = LibraryFiles.MovieSuspect(v, "Saw 3D", "Saw 3D: The Final Chapter", 2010);
        LibraryFiles.MarkSequelMismatch(group, "Saw 3D", "Saw 3D: The Final Chapter");
        Assert.NotNull(saw3.Suspect);
        Assert.Contains("3 × 7", saw3.Suspect + saw7.Suspect);
        Assert.Empty(LibraryFiles.DefaultDelete(LibraryFiles.BestFirst(group)));

        var sw4 = new LibraryVersion { Path = "/Filmy/star wars/Star Wars 04 Nová naděje.mkv" };
        var solo = new LibraryVersion { Path = "/Filmy/star wars/Star wars SOLO .mkv" };
        var solo2 = new LibraryVersion { Path = "/Filmy/Solo.A.Star.Wars.Story.2018.BRRip.XviD.AC3-EVO/Solo.A.Star.Wars.Story.2018.BRRip.XviD.AC3-EVO.avi" };
        var sw = new List<LibraryVersion> { sw4, solo, solo2 };
        foreach (var v in sw) v.Suspect = LibraryFiles.MovieSuspect(v, "Solo: Star Wars Story", "Solo: A Star Wars Story", 2018);
        LibraryFiles.MarkSequelMismatch(sw, "Solo: Star Wars Story", "Solo: A Star Wars Story");
        Assert.NotNull(sw4.Suspect);
        Assert.Null(solo.Suspect);
        Assert.Null(solo2.Suspect);

        // stejné číslo ve všech verzích (Harry Potter 4 ve třech kvalitách) → nic podezřelého
        var hp = new List<LibraryVersion>
        {
            new() { Path = "/Filmy/Harry Potter 4 2160p.mkv" }, new() { Path = "/Filmy/Harry Potter 4 1080p.mkv" }, new() { Path = "/Filmy/Harry Potter 4.avi" },
        };
        foreach (var v in hp) v.Suspect = LibraryFiles.MovieSuspect(v, "Harry Potter a Ohnivý pohár", "Harry Potter and the Goblet of Fire", 2005);
        LibraryFiles.MarkSequelMismatch(hp, "Harry Potter a Ohnivý pohár", "Harry Potter and the Goblet of Fire");
        Assert.All(hp, v => Assert.Null(v.Suspect));
    }

    [Theory]
    [InlineData("Saw 3", new[] { 3 })]
    [InlineData("Rocky IV", new[] { 4 })]
    [InlineData("Star Wars 04 Nová naděje", new[] { 4 })]
    [InlineData("Saw 3D", new int[0])]
    [InlineData("Blade Runner 2049", new int[0])]
    [InlineData("Vetřelec v Praze", new int[0])]
    public void SequelNumbers(string title, int[] expected) =>
        Assert.Equal(expected.ToHashSet(), LibraryFiles.SequelNumbers(title));

    [Theory]
    [InlineData("Černobyl E01 CZ dabing.avi", 1)]
    [InlineData("Chernobyl.2019.E1.WEBRip.XViD.CZ.avi", 1)]
    [InlineData("Černobyl 2. díl.avi", 2)]
    [InlineData("Seriál - Epizoda 12.mkv", 12)]
    [InlineData("Epizoda bez čísla.avi", null)]
    [InlineData("Film 1080p x264 AC3.mkv", null)]
    public void LoneEpisode(string name, int? expected) =>
        Assert.Equal(expected, FileNameParser.LoneEpisode(name));

    [Fact]
    public void UnnumberedEpisodeIsSuspect()
    {
        var v = new LibraryVersion { Path = "/Serialy/Černobyl/Černobyl E02 CZ dabing.avi" };
        var why = LibraryFiles.EpisodeSuspect(v, null, null);
        Assert.Contains("S01E02", why);
        Assert.Equal(2, v.FileEpisode);

        var unknown = new LibraryVersion { Path = "/Serialy/Černobyl/Černobyl CZ dabing.avi" };
        Assert.Contains("ručně", LibraryFiles.EpisodeSuspect(unknown, null, null));
        Assert.Null(unknown.FileEpisode);
    }

    [Fact]
    public void MoveLeavesNoTempFileAndTwoMovesDoNotCopy()
    {
        var movies = Path.Combine(_root, "Filmy");
        var series = Path.Combine(_root, "Serialy");
        Directory.CreateDirectory(movies);
        var src = Path.Combine(movies, "Skrytá tvář sportu_S01E02_Přes trávu k vavřínům.mp4");
        File.WriteAllText(src, "video");
        var dest = Path.Combine(series, "Skrytá tvář sportu", "Season 01");
        var moved = LibraryFiles.MoveVideo(src, dest, "Skrytá tvář sportu - S01E02", [movies, series]);
        Assert.Equal(["Skrytá tvář sportu - S01E02.mp4"], Directory.GetFiles(dest).Select(Path.GetFileName));
        Assert.Equal("video", File.ReadAllText(moved));

        // druhé kliknutí na už přesunutý soubor nesmí vyrobit „(2)"
        Assert.Throws<FileNotFoundException>(() => LibraryFiles.MoveVideo(src, dest, "Skrytá tvář sportu - S01E02", [movies, series]));
        Assert.Single(Directory.GetFiles(dest));
    }

    // Skutečné soubory ve složce seriálu Hospoda (22. 10. 2026)
    [Theory]
    [InlineData("/Serialy/Hospoda/Hunger Games-Síla vzdoru-1.část (2014) CZ-dabing TOP.avi", 7380, true)]
    [InlineData("/Serialy/Hospoda/Dunkerk (2017,cz,dabing,HQ)ddd.avi", 6420, true)]
    [InlineData("/Serialy/Hospoda/Hunger Games-Vražedná pomsta (2013) CZ-dabing.avi", null, true)]
    [InlineData("/Serialy/Hospoda/hospoda.19.bezdomovec.avi", 1620, false)]
    [InlineData("/Serialy/Hospoda/Hospoda-35-Hra-HD.avi", 5000, false)]
    [InlineData("/Serialy/BBC_Sexualita/Vlasy.avi", 3000, false)]
    public void MovieInSeries(string path, int? seconds, bool movie) =>
        Assert.Equal(movie, LibraryFiles.MovieInSeries(new LibraryVersion { Path = path, DurationSec = seconds }, ["Hospoda", "BBC Sexualita"]) != null);

    [Fact]
    public void PreferSmallerPicksSmallestAboveMinimum()
    {
        FsFile F(string id, string name, long mb, string res) { var f = new FsFile { Id = id, FileName = name, DownloadUrl = "x", SizeBytes = mb << 20, Resolution = res }; FileNameParser.Fill(f); return f; }
        var big = F("5g", "Polednice 2016 CZ 1080p.mkv", 5000, "1080p");
        var mid = F("2g", "Polednice.2016.CZ.1080p.mkv", 2000, "1080p");
        var tiny = F("700", "Polednice-2016-CZ-1080p.mkv", 700, "1080p");
        var sd = F("sd", "Polednice 2016 CZ.avi", 1600, "720x400");
        var t = new SelectTarget { Kind = MediaKind.Movie, Title = "Polednice", Year = 2016 };
        var normal = FileSelector.Rank([big, mid, tiny, sd], t, new FileSelectorOptions { MaxQuality = "1080p" });
        Assert.Equal("5g", normal[0].File.Id); // výchozí: větší (lepší datový tok)
        var small = FileSelector.Rank([big, mid, tiny, sd], t, new FileSelectorOptions { MaxQuality = "1080p", PreferSmaller = true, MinMovieSizeMb = 1500 });
        Assert.Equal("2g", small[0].File.Id); // nejmenší Full HD nad 1,5 GB
        Assert.DoesNotContain(small, r => r.File.Id == "700");
        Assert.True(small.FindIndex(r => r.File.Id == "5g") < small.FindIndex(r => r.File.Id == "sd")); // kvalita má pořád přednost
    }

    [Fact]
    public void MinQualityFiltersCandidates()
    {
        var sd = new FsFile { Id = "1", FileName = "Pelisky 1999 CZ.avi", DownloadUrl = "x", SizeBytes = 700L << 20, Resolution = "608x400" };
        var hd = new FsFile { Id = "2", FileName = "Pelisky 1999 CZ.mkv", DownloadUrl = "x", SizeBytes = 2L << 30, Resolution = "1080p" };
        var uhd = new FsFile { Id = "3", FileName = "Pelisky 1999 CZ UHD.mkv", DownloadUrl = "x", SizeBytes = 8L << 30, Resolution = "2160p" };
        foreach (var f in new[] { sd, hd, uhd }) FileNameParser.Fill(f);
        var t = new SelectTarget { Kind = MediaKind.Movie, Title = "Pelíšky", Year = 1999 };
        var ranked = FileSelector.Rank([sd, hd, uhd], t, new FileSelectorOptions { MinQuality = "1080p", MaxQuality = "1080p" });
        Assert.Single(ranked);
        Assert.Equal("2", ranked[0].File.Id);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (Exception)
        {
        }
    }
}
