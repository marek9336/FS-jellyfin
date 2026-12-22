using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Fastshare.Core;

/// <summary>
/// Práce se soubory v knihovně: která verze je lepší a bezpečné mazání. Mazat se smí jen soubor
/// uvnitř některé knihovny Jellyfinu, nikdy složka knihovny sama. Čistý C#, testuje se v Tests/.
/// </summary>
public static class LibraryFiles
{
    private static readonly HashSet<string> SidecarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".srt", ".sub", ".idx", ".ass", ".ssa", ".vtt", ".nfo", ".jpg", ".jpeg", ".png", ".txt",
    };

    /// <summary>Kvalita z rozlišení videa (šířka chytá formát 2.40:1, „1920x800" = 1080p).</summary>
    public static string? QualityOf(int width, int height)
    {
        if (width <= 0 && height <= 0)
        {
            return null;
        }

        if (height >= 2000 || width >= 3500)
        {
            return "4K";
        }

        if (height >= 1000 || width >= 1800)
        {
            return "1080p";
        }

        if (height >= 700 || width >= 1200)
        {
            return "720p";
        }

        return "SD";
    }

    public static int Level(string? quality) =>
        quality != null && FileSelector.QualityLevels.TryGetValue(quality, out var l) ? l : 0;

    /// <summary>
    /// Seřadí verze od nejlepší: kvalita (SD &lt; 720p &lt; 1080p &lt; 4K), pak skutečné rozlišení
    /// (404p &gt; 360p), pak datový tok, pak velikost.
    /// </summary>
    public static List<LibraryVersion> BestFirst(IEnumerable<LibraryVersion> versions) =>
        versions
            .OrderByDescending(v => Level(v.Quality))
            .ThenByDescending(v => (long)v.Width * v.Height)
            .ThenByDescending(v => v.Bitrate ?? 0)
            .ThenByDescending(v => v.SizeBytes)
            .ToList();

    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "the", "and", "a", "an", "of", "a", "v", "ve", "na", "se", "do", "z", "ze", "i", "u", "o", "cz", "en", "dabing", "dab", "tit", "film",
    };

    /// <summary>Mají dva názvy společné aspoň jedno významné slovo? („Thor Temný svět" × „Thor: Temný svět")</summary>
    public static bool TitlesOverlap(string? a, string? b)
    {
        var wa = TitleWords(a);
        var wb = TitleWords(b);
        return wa.Count > 0 && wb.Count > 0 && wa.Overlaps(wb);
    }

    /// <summary>Významná slova názvu: bez diakritiky, od 3 písmen, bez čísel a slov jako „the", „film", „dabing".</summary>
    private static HashSet<string> TitleWords(string? s) => FileNameParser.Normalize(s).Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(w => w.Length >= 3 && !Stop.Contains(w) && !w.All(char.IsDigit))
        .ToHashSet();

    /// <summary>
    /// Je název souboru opravdu název filmu (českého, původního, nebo obou)? Přísnější než TitlesOverlap, pro mazání bez
    /// ptaní: Jellyfin umí dát pod jeden film celou sérii (Piráti z Karibiku 4×) a délky se liší o minuty. Nesmí tedy nic
    /// přebývat („Na konci světa" u „Na vlnách podivna", „cd1"), chybět („Matrix" u „Matrix Reloaded") ani nesedět číslo dílu.
    /// </summary>
    public static bool TitleMatches(string? fileTitle, string? name, string? originalTitle)
    {
        var file = TitleWords(fileTitle);
        var numbers = SequelNumbers(fileTitle);
        bool Whole(string? title)
        {
            var words = TitleWords(title);
            return words.Count > 0 && file.IsSupersetOf(words) && numbers.SetEquals(SequelNumbers(title));
        }

        var known = TitleWords(name);
        known.UnionWith(TitleWords(originalTitle));
        return file.IsSubsetOf(known) && (Whole(name) || Whole(originalTitle));
    }

    private static readonly Dictionary<string, int> Roman = new(StringComparer.Ordinal)
    {
        ["ii"] = 2, ["iii"] = 3, ["iv"] = 4, ["vi"] = 6, ["vii"] = 7, ["viii"] = 8, ["ix"] = 9, ["xi"] = 11, ["xii"] = 12,
    };

    /// <summary>
    /// Čísla dílů filmové série v názvu („Saw 3" → 3, „Star Wars 04" → 4, „Rocky IV" → 4). Roky,
    /// „3D" ani jednopísmenné římské (i, v, x jsou i česká slova) se nepočítají.
    /// </summary>
    public static HashSet<int> SequelNumbers(string? title)
    {
        var set = new HashSet<int>();
        foreach (var w in FileNameParser.Normalize(title).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (w.Length <= 2 && w.All(char.IsDigit) && int.TryParse(w, out var n) && n is > 0 and <= 30)
            {
                set.Add(n);
            }
            else if (Roman.TryGetValue(w, out var r))
            {
                set.Add(r);
            }
        }

        return set;
    }

    private static string Nums(IEnumerable<int> n) => string.Join(", ", n.OrderBy(x => x));

    /// <summary>
    /// Verze jednoho filmu mají v názvech různá čísla dílů („Saw 3" × „Saw 7", „Star Wars 04" × „Solo")
    /// → nejspíš různé filmy série, které Jellyfin identifikoval jako jeden. Označí verze, jejichž číslo
    /// není v názvu filmu.
    /// </summary>
    public static void MarkSequelMismatch(List<LibraryVersion> versions, string? name, string? originalTitle)
    {
        var sets = versions.Select(v => SequelNumbers(v.FileTitle ?? Path.GetFileNameWithoutExtension(v.Path))).ToList();
        if (sets.Select(Nums).Distinct(StringComparer.Ordinal).Count() < 2)
        {
            return;
        }

        var movie = SequelNumbers(name);
        movie.UnionWith(SequelNumbers(originalTitle));
        var label = string.Join(" × ", sets.Select(x => x.Count > 0 ? Nums(x) : "bez čísla").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        for (var i = 0; i < versions.Count; i++)
        {
            if (versions[i].Suspect == null && sets[i].Count > 0 && !sets[i].Overlaps(movie))
            {
                versions[i].Suspect = $"verze mají v názvu různá čísla dílů ({label}) — nejspíš jiný film série";
            }
        }
    }

    /// <summary>Doplní k verzi, co o sobě říká název souboru.</summary>
    public static FsFile Describe(LibraryVersion v)
    {
        var f = new FsFile { FileName = Path.GetFileName(v.Path) };
        FileNameParser.Fill(f);
        v.FileTitle = f.Title;
        v.FileYear = f.Year;
        v.FileSeason = f.Season;
        v.FileEpisode = f.Episode;
        return f;
    }

    /// <summary>
    /// Sedí soubor k filmu? Vrací důvod podezření, nebo null. Díl seriálu ve filmech, jiný rok
    /// (o víc než 1), nebo žádné společné slovo s názvem filmu ani se složkou, ve které leží.
    /// </summary>
    public static string? MovieSuspect(LibraryVersion v, string? name, string? originalTitle, int? year)
    {
        var f = Describe(v);
        if (f.Episode != null)
        {
            return $"soubor je podle názvu díl seriálu ({f.Title} S{f.Season:D2}E{f.Episode:D2})";
        }

        if (year is > 0 && f.Year is > 0 && Math.Abs(year.Value - f.Year.Value) > 1)
        {
            return $"podle názvu souboru je to {f.Title} ({f.Year}), ne film z roku {year}";
        }

        var fileNums = SequelNumbers(f.Title);
        var movieNums = SequelNumbers(name);
        movieNums.UnionWith(SequelNumbers(originalTitle));
        if (fileNums.Count > 0 && movieNums.Count > 0 && !fileNums.Overlaps(movieNums))
        {
            return $"podle názvu souboru je to díl {Nums(fileNums)}, film „{name}“ má {Nums(movieNums)}";
        }

        var folder = Path.GetFileName(Path.GetDirectoryName(v.Path) ?? string.Empty);
        if (!TitlesOverlap(f.Title, name) && !TitlesOverlap(f.Title, originalTitle)
            && !TitlesOverlap(folder, name) && !TitlesOverlap(folder, originalTitle))
        {
            return $"název souboru („{f.Title}“) nesedí k filmu";
        }

        return null;
    }

    /// <summary>
    /// Je „díl" ve Seriálech ve skutečnosti film („Hospoda/Hunger Games-Síla vzdoru-1.část (2014).avi",
    /// „Dunkerk (2017).avi")? Název nemá nic společného se seriálem a soubor je dlouhý jako film (70+ min),
    /// nebo délka neznámá a v názvu je rok. Vrací důvod, nebo null.
    /// </summary>
    public static string? MovieInSeries(LibraryVersion v, IEnumerable<string?> seriesTitles)
    {
        var f = new FsFile { FileName = Path.GetFileName(v.Path) };
        FileNameParser.Fill(f);
        if (f.Episode != null || seriesTitles.Any(t => TitlesOverlap(f.Title, t)))
        {
            return null;
        }

        if (v.DurationSec is >= 70 * 60)
        {
            return $"{v.DurationSec / 3600} h {v.DurationSec % 3600 / 60} min a název nesedí k seriálu";
        }

        return v.DurationSec == null && f.Year != null ? $"v názvu je rok {f.Year} a název nesedí k seriálu" : null;
    }

    /// <summary>Sedí soubor k dílu? Název souboru říká jiné SxxEyy → důvod, jinak null.</summary>
    public static string? EpisodeSuspect(LibraryVersion v, int? season, int? episode)
    {
        var f = Describe(v);
        if (f.Episode == null && FileNameParser.LoneEpisode(Path.GetFileName(v.Path)) is { } lone)
        {
            // „Černobyl E01 CZ dabing" — díl bez řady; řadu vezme z Jellyfinu, jinak 1
            v.FileEpisode = lone;
            v.FileSeason = null;
            f.Episode = lone;
        }

        if (episode == null)
        {
            return f.Episode != null
                ? $"Jellyfin díl neočísloval — podle názvu souboru je to S{f.Season ?? season ?? 1:D2}E{f.Episode:D2}"
                : "Jellyfin díl neočísloval a z názvu souboru číslo nejde vyčíst — zařaď ho ručně";
        }

        if (f.Episode != null && (f.Episode != episode || (f.Season != null && f.Season != season)))
        {
            return $"podle názvu souboru je to S{f.Season ?? season:D2}E{f.Episode:D2}, Jellyfin ho má jako S{season:D2}E{episode:D2}";
        }

        return null;
    }

    /// <summary>Označí verze, které se délkou liší od nejlepší o víc než 5 minut (prodloužená verze).</summary>
    public static void MarkLengths(List<LibraryVersion> bestFirst)
    {
        var best = bestFirst.FirstOrDefault()?.DurationSec;
        foreach (var v in bestFirst.Skip(1))
        {
            if (best is > 0 && v.DurationSec is > 0 && Math.Abs(v.DurationSec.Value - best.Value) > 300)
            {
                var diff = (v.DurationSec.Value - best.Value) / 60;
                v.LengthNote = diff > 0
                    ? $"o {diff} min delší než nejlepší verze — možná prodloužená verze"
                    : $"o {-diff} min kratší než nejlepší verze";
            }
        }
    }

    /// <summary>Které verze předem zaškrtnout ke smazání: horší, ne podezřelé a ne jiné délky.</summary>
    public static List<string> DefaultDelete(List<LibraryVersion> bestFirst) =>
        bestFirst.Skip(1).Where(v => v.Suspect == null && v.LengthNote == null).Select(v => v.Path).ToList();

    /// <summary>
    /// Strop kvality pro automatické mazání horších verzí (Nastavení „Horší verze duplicit mazat automaticky"):
    /// "off" = nikdy, "SD" / "720p" / "1080p" = do té kvality včetně, "all" = vždy. Nevyplněno = SD, nebo „vždy",
    /// když bylo zapnuté staré „…a automaticky nahradit" (AutoReplaceSmaller, do 0.22).
    /// </summary>
    public static int AutoDeleteMaxLevel(string? mode, bool legacyReplaceAll) => mode switch
    {
        "off" => 0,
        "all" => int.MaxValue,
        null or "" => legacyReplaceAll ? int.MaxValue : Level("SD"),
        _ => Level(mode),
    };

    private static readonly Regex DiscNumber = new(@"\b(?:cd|dis[ck]|dvd) ?\d{1,2}\b", RegexOptions.Compiled);

    private static readonly Regex PartNumber = new(@"\b(?:part|pt|cast|dil) ?\d{1,2}\b|\b\d{1,2} ?(?:cast|dil)\b", RegexOptions.Compiled);

    /// <summary>
    /// Je soubor jen kus filmu („cd1", „(disc 2)", „1. část")? Druhý kus není druhá verze. Film, který má část přímo
    /// v názvu („Relikvie smrti – část 1"), se za kus nepočítá.
    /// </summary>
    private static bool IsSplitPart(string path, string? name, string? originalTitle)
    {
        var file = FileNameParser.Normalize(Path.GetFileNameWithoutExtension(path));
        return DiscNumber.IsMatch(file)
            || (PartNumber.IsMatch(file) && !PartNumber.IsMatch(FileNameParser.Normalize(name)) && !PartNumber.IsMatch(FileNameParser.Normalize(originalTitle)));
    }

    /// <summary>
    /// Které verze filmu smazat bez ptaní (cesty). Nikdo to nekontroluje a smazané se nevrátí, takže jen když je jisté všechno:
    ///  - v celé skupině není nic podezřelého (jinak Jellyfin nejspíš míchá různé filmy),
    ///  - mazaná i nejlepší verze jsou celé videosoubory (ne DVD složka ani „cd1") s názvem filmu a známou kvalitou i délkou
    ///    (rozdíl do 5 min),
    ///  - mazaná má kvalitu do stropu `maxLevel` a horší než nejlepší (u „vždy" stačí stejná),
    ///  - nejlepší má zvuk v hlavním jazyce `mainLang` a všechny jazyky mazané verze (titulky stačí i jako zvuk) — většina
    ///    starých SD souborů jazyk zvuku neuvádí, a bývá to jediný dabing.
    /// Všechno ostatní zůstane v Duplicitách k ručnímu smazání. `s.Versions` jsou seřazené od nejlepší.
    /// </summary>
    public static List<string> AutoDelete(Suggestion s, int maxLevel, string? mainLang)
    {
        if (maxLevel <= 0 || s.Versions.Count < 2 || s.Versions.Any(v => v.Suspect != null))
        {
            return new();
        }

        bool Sure(LibraryVersion v) => IsVideoFile(v.Path) && !IsSplitPart(v.Path, s.Title, s.OriginalTitle) && Level(v.Quality) > 0 && v.DurationSec is > 0
            && TitleMatches(v.FileTitle ?? Describe(v).Title, s.Title, s.OriginalTitle);

        var best = s.Versions[0];
        var bestLevel = Level(best.Quality);
        var main = LangVariant.Normalize(mainLang);
        var audio = best.AudioLangs.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var any = best.SubLangs.Concat(audio).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!Sure(best) || (main != null && !audio.Contains(main)))
        {
            return new();
        }

        return s.Versions.Skip(1)
            .Where(v => Sure(v) && Math.Abs(v.DurationSec!.Value - best.DurationSec!.Value) <= 300)
            .Where(v => Level(v.Quality) <= maxLevel && (Level(v.Quality) < bestLevel || (maxLevel == int.MaxValue && Level(v.Quality) == bestLevel)))
            .Where(v => v.AudioLangs.All(audio.Contains) && v.SubLangs.All(any.Contains) && (main != null || v.AudioLangs.Count > 0))
            .Select(v => v.Path)
            .ToList();
    }

    /// <summary>
    /// Přesune video (a jeho doprovodné soubory se stejným základem názvu) do `destDir` pod názvem
    /// `newBaseName` (bez přípony; null = původní). Obojí musí ležet v knihovnách. Vrací novou cestu.
    /// </summary>
    public static string MoveVideo(string path, string destDir, string? newBaseName, IReadOnlyCollection<string> libraryRoots)
    {
        if (!IsInsideLibrary(path, libraryRoots) || !IsInsideLibrary(Path.Combine(destDir, "x"), libraryRoots))
        {
            throw new InvalidOperationException("Přesouvat jde jen v rámci knihoven Jellyfinu: " + path + " → " + destDir);
        }

        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Soubor už neexistuje", path);
        }

        Directory.CreateDirectory(destDir);
        var dir = Path.GetDirectoryName(path)!;
        var oldBase = Path.GetFileNameWithoutExtension(path);
        var newBase = MediaOrganizer.Sanitize(string.IsNullOrWhiteSpace(newBaseName) ? oldBase : newBaseName);
        var wanted = Path.Combine(destDir, newBase + Path.GetExtension(path));

        // Soubor už je tam, kam má jít („Zařadit jako S03E07" u dílu, který tak už jmenuje): nepřesouvat sám na sebe —
        // cíl by byl „obsazený" a vznikl by „S03E07 (2).avi" (Bořiči mýtů, 4. 11.). Jen smazat zastaralá metadata.
        if (string.Equals(Path.GetFullPath(wanted), Path.GetFullPath(path), StringComparison.Ordinal))
        {
            DropStaleMetadata(dir, oldBase);
            return path;
        }

        var target = MediaOrganizer.EnsureUniquePath(wanted);
        var finalBase = Path.GetFileNameWithoutExtension(target);

        // Mezi Filmy a Seriály (jiné připojení) se soubor kopíruje, u 4 GB i minuty. Kopie jde do skrytého
        // souboru (Jellyfin tečkové soubory ignoruje) a pod pravé jméno se přejmenuje až celá — jinak by
        // sken knihovny zařadil polovičatý soubor a další pokus by vyrobil „(2)".
        var temp = Path.Combine(destDir, "." + finalBase + Path.GetExtension(path) + ".fsmove");
        try
        {
            File.Move(path, temp, true);
        }
        catch
        {
            if (File.Exists(path) && File.Exists(temp))
            {
                File.Delete(temp);
            }

            throw;
        }

        File.Move(temp, target);

        // doprovodné soubory (titulky „Film.cs.srt") se stejným základem názvu jdou s videem;
        // .nfo a náhled dílu ne — popisují původní zařazení (S01E07) a Jellyfin je čte přednostně před názvem souboru
        DropStaleMetadata(dir, oldBase);
        foreach (var f in Directory.EnumerateFiles(dir).ToList())
        {
            var name = Path.GetFileName(f);
            if (name.StartsWith(oldBase + ".", StringComparison.Ordinal) && SidecarExtensions.Contains(Path.GetExtension(f)))
            {
                var suffix = name[oldBase.Length..];
                try
                {
                    File.Move(f, MediaOrganizer.EnsureUniquePath(Path.Combine(destDir, finalBase + suffix)));
                }
                catch (IOException)
                {
                    // titulky navíc nesmí shodit přesun videa
                }
            }
        }

        // náhledy pro posuvník (trickplay) patří k obrazu, ne k zařazení — přesunout, ať je Jellyfin negeneruje znovu
        var trick = Path.Combine(dir, oldBase + ".trickplay");
        var trickTarget = Path.Combine(destDir, finalBase + ".trickplay");
        if (Directory.Exists(trick) && !Directory.Exists(trickTarget))
        {
            try
            {
                Directory.Move(trick, trickTarget);
            }
            catch (IOException)
            {
                // mezi připojeními Directory.Move nejde — Jellyfin si je vyrobí znovu
            }
        }

        return target;
    }

    /// <summary>
    /// Smaže metadata, která Jellyfin u souboru uložil (Název.nfo, Název-thumb.jpg): po přejmenování / přečíslování by
    /// tvrdila staré zařazení — Jellyfin bere řadu a díl z .nfo přednostně (Bořiči mýtů „S03E07" s &lt;season&gt;1&lt;/season&gt;).
    /// Jellyfin je po obnově zapíše znovu, správně. Vrací smazané.
    /// </summary>
    public static List<string> DropStaleMetadata(string dir, string baseName)
    {
        var gone = new List<string>();
        foreach (var name in new[] { baseName + ".nfo", baseName + "-thumb.jpg", baseName + "-thumb.png" })
        {
            var f = Path.Combine(dir, name);
            try
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                    gone.Add(f);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return gone;
    }

    /// <summary>Složka seriálu = první úroveň pod kořenem knihovny („/Serialy/Bořiči mýtů"); mimo knihovnu null.</summary>
    public static string? SeriesFolder(string path, IEnumerable<string> libraryRoots)
    {
        var full = Path.GetFullPath(path);
        foreach (var root in libraryRoots.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            if (full.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                var first = full[(r.Length + 1)..].Split(Path.DirectorySeparatorChar)[0];
                return first.Length > 0 ? Path.Combine(r, first) : null;
            }
        }

        return null;
    }

    /// <summary>
    /// Kam uložit díl řady `season`, aby ho Jellyfin očísloval podle názvu souboru: do složky seriálu, nebo do složky
    /// té řady přímo pod ní. Hlubší složka nejde — Jellyfin bere za řadu složku hned pod seriálem, takže
    /// „…/Všechny série/1.Serie/Season 05/X - S05E04.avi" je pro něj S01E04 (Bořiči mýtů, 4. 11.).
    /// `preferred` = složka, kterou by díl dostal (vedle stávající verze); `childDirs` = podsložky seriálu.
    /// </summary>
    public static string SeasonDir(string seriesFolder, int season, string? preferred, IEnumerable<string> childDirs)
    {
        var root = Path.GetFullPath(seriesFolder).TrimEnd(Path.DirectorySeparatorChar);
        if (!string.IsNullOrEmpty(preferred))
        {
            var p = Path.GetFullPath(preferred).TrimEnd(Path.DirectorySeparatorChar);
            if (p == root
                || (Path.GetDirectoryName(p) == root && EpisodeGuess.SeasonFromFolder(Path.GetFileName(p)) == season))
            {
                return p;
            }
        }

        var existing = childDirs
            .Select(d => Path.GetFullPath(d).TrimEnd(Path.DirectorySeparatorChar))
            .Where(d => Path.GetDirectoryName(d) == root && EpisodeGuess.SeasonFromFolder(Path.GetFileName(d)) == season)
            .OrderBy(d => d, StringComparer.Ordinal)
            .FirstOrDefault();
        return existing ?? Path.Combine(root, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Season {season:D2}"));
    }

    /// <summary><see cref="SeasonDir(string,int,string?,IEnumerable{string})"/> s podsložkami z disku; mimo knihovnu vrátí `preferred`.</summary>
    public static string? SeasonDirOnDisk(string anyPathInSeries, int season, string? preferred, IEnumerable<string> libraryRoots)
    {
        var series = SeriesFolder(anyPathInSeries, libraryRoots);
        if (series == null)
        {
            return preferred;
        }

        IEnumerable<string> children;
        try
        {
            children = Directory.Exists(series) ? Directory.GetDirectories(series) : Array.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            children = Array.Empty<string>();
        }

        return SeasonDir(series, season, preferred, children);
    }

    /// <summary>
    /// Smaže skladbu (a její .lrc se stejným jménem). Na rozdíl od <see cref="DeleteVideo"/> nikdy nemaže složku s dalšími
    /// soubory — složka alba bez „videa" je u hudby normální; prázdná složka se smaže.
    /// </summary>
    public static List<string> DeleteAudio(string path, IReadOnlyCollection<string> libraryRoots)
    {
        if (!IsInsideLibrary(path, libraryRoots))
        {
            throw new InvalidOperationException("Soubor není v žádné knihovně Jellyfinu, nemažu ho: " + path);
        }

        var deleted = new List<string>();
        if (!File.Exists(path))
        {
            return deleted;
        }

        var dir = Path.GetDirectoryName(path)!;
        File.Delete(path);
        deleted.Add(path);
        var lrc = Path.Combine(dir, Path.GetFileNameWithoutExtension(path) + ".lrc");
        if (File.Exists(lrc))
        {
            File.Delete(lrc);
            deleted.Add(lrc);
        }

        var isRoot = libraryRoots.Any(r => string.Equals(
            Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal));
        if (!isRoot && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
        {
            Directory.Delete(dir);
        }

        return deleted;
    }

    /// <summary>Leží cesta uvnitř některé knihovny (a není to knihovna sama)?</summary>
    public static bool IsInsideLibrary(string path, IEnumerable<string> libraryRoots)
    {
        var full = Path.GetFullPath(path);
        foreach (var root in libraryRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (full.StartsWith(r, StringComparison.Ordinal) && full.Length > r.Length)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Smaže video a jeho doprovodné soubory se stejným základem názvu („Film.cs.srt", „Film.nfo").
    /// Když po tom ve složce filmu (ne v knihovně samé) nezbyde žádné video, smaže i zbytek složky.
    /// Vrací smazané soubory. Mimo knihovnu nesmaže nic (výjimka).
    /// </summary>
    public static List<string> DeleteVideo(string path, IReadOnlyCollection<string> libraryRoots)
    {
        if (!IsInsideLibrary(path, libraryRoots))
        {
            throw new InvalidOperationException("Soubor není v žádné knihovně Jellyfinu, nemažu ho: " + path);
        }

        var deleted = new List<string>();
        if (!File.Exists(path))
        {
            return deleted;
        }

        var dir = Path.GetDirectoryName(path)!;
        var baseName = Path.GetFileNameWithoutExtension(path);
        File.Delete(path);
        deleted.Add(path);

        // „Film - [1080p CZ].mp4" vedle „Film - [1080p CZ].mkv" (nebo „Film.avi" vedle „Film.CZ.mkv"): titulky a .nfo, které
        // patří i videu, co zůstává, nechat
        var others = Directory.EnumerateFiles(dir).Where(IsVideoFile).Select(f => Path.GetFileNameWithoutExtension(f) + ".")
            .Where(b => b.Length > baseName.Length).ToList();
        foreach (var f in Directory.GetFiles(dir))
        {
            var name = Path.GetFileName(f);
            if (name.StartsWith(baseName + ".", StringComparison.Ordinal) && SidecarExtensions.Contains(Path.GetExtension(f))
                && !others.Any(b => name.StartsWith(b, StringComparison.Ordinal)))
            {
                File.Delete(f);
                deleted.Add(f);
            }
        }

        // Složka filmu („Film (2016)/") bez videa už nemá smysl — ale nikdy ne kořen knihovny
        var isRoot = libraryRoots.Any(r => string.Equals(
            Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal));
        if (!isRoot && Directory.Exists(dir) && !Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any(IsVideoFile))
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                deleted.Add(f);
            }

            Directory.Delete(dir, true);
        }

        return deleted;
    }

    private static bool IsVideoFile(string path)
    {
        var f = new FsFile { FileName = Path.GetFileName(path) };
        FileNameParser.Fill(f);
        return f.IsVideo;
    }
}
