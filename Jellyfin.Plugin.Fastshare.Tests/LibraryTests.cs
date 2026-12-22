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

    private static LibraryVersion Ver(string file, string? quality, int? min = 108, string audio = "CZ", string subs = "") => new()
    {
        Path = file.StartsWith('/') ? file : "/Filmy/" + file, Quality = quality, DurationSec = min * 60,
        AudioLangs = [.. audio.Split(',', StringSplitOptions.RemoveEmptyEntries)], SubLangs = [.. subs.Split(',', StringSplitOptions.RemoveEmptyEntries)],
    };

    private static List<string> Auto(string mode, string name, string original, params LibraryVersion[] versions) =>
        LibraryFiles.AutoDelete(
            new Suggestion { Kind = "duplicate", Title = name, OriginalTitle = original, Versions = LibraryFiles.BestFirst(versions) },
            LibraryFiles.AutoDeleteMaxLevel(mode, false), "CZ").Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal).ToList();

    // Marek 22. 12. 2026: SD duplicity mazat hned, HD a výš jen ručně (pokud to nezvolí jinak)
    [Fact]
    public void AutoDeleteOnlyWorseUpToLimit()
    {
        Assert.Equal(1, LibraryFiles.AutoDeleteMaxLevel(null, false)); // výchozí SD
        Assert.Equal(int.MaxValue, LibraryFiles.AutoDeleteMaxLevel(null, true)); // dřívější „…a automaticky nahradit"
        Assert.Equal(0, LibraryFiles.AutoDeleteMaxLevel("off", true));
        Assert.Equal(0, LibraryFiles.AutoDeleteMaxLevel("nesmysl", true));

        LibraryVersion[] all = [Ver("Deadpool SD.avi", "SD"), Ver("Deadpool HD.mkv", "720p", 110), Ver("Deadpool FHD.mkv", "1080p"), Ver("Deadpool.mp4", "1080p", 105)];
        all[2].Bitrate = 9_000_000;
        Assert.Empty(Auto("off", "Deadpool", "Deadpool", all));
        Assert.Equal(["Deadpool SD.avi"], Auto("SD", "Deadpool", "Deadpool", all));
        Assert.Equal(["Deadpool HD.mkv", "Deadpool SD.avi"], Auto("720p", "Deadpool", "Deadpool", all));
        Assert.Equal(["Deadpool HD.mkv", "Deadpool SD.avi"], Auto("1080p", "Deadpool", "Deadpool", all)); // stejná kvalita ne
        Assert.Equal(["Deadpool HD.mkv", "Deadpool SD.avi", "Deadpool.mp4"], Auto("all", "Deadpool", "Deadpool", all)); // „vždy" i stejná
        Assert.Empty(Auto("all", "Deadpool", "Deadpool", Ver("Deadpool SD.avi", "SD")));
    }

    // 580 z 948 SD filmů v knihovně nemá u zvuku jazyk — bývá to jediný dabing
    [Fact]
    public void AutoDeleteNeverLosesLanguage()
    {
        List<string> Sd(string audio, string subs, string bestAudio, string bestSubs = "") =>
            Auto("all", "Focus", "Focus", Ver("Focus.avi", "SD", 105, audio, subs), Ver("Focus.mkv", "1080p", 105, bestAudio, bestSubs));
        Assert.Single(Sd("CZ", "", "CZ,EN"));
        Assert.Single(Sd("", "", "CZ")); // neznámý jazyk, ale český dabing zůstává
        Assert.Single(Sd("EN", "CZ", "CZ,EN")); // české titulky nahradí český zvuk
        Assert.Empty(Sd("", "", "EN")); // neznámý jazyk = nejspíš jediný dabing
        Assert.Empty(Sd("CZ", "", "EN"));
        Assert.Empty(Sd("CZ", "", "")); // u lepší verze jazyk nevíme
        Assert.Empty(Sd("EN", "CZ", "EN")); // jediné české titulky
        Assert.Empty(Sd("SK", "", "CZ,EN"));
        Assert.Empty(Sd("CZ", "PL", "CZ"));
    }

    [Fact]
    public void AutoDeleteOnlyWhenSure()
    {
        // DVD složka: Jellyfin u ní hlásí SD 720×576, jazyk nezná (Matrix, Hon na čarodějnice)
        Assert.Empty(Auto("all", "Matrix Revolutions", "The Matrix Revolutions", Ver("/Filmy/Matrix/MATRIX REVOLUTIONS", "SD", 129, ""), Ver("Matrix Revolutions.mkv", "1080p", 129)));
        // neznámá délka nebo kvalita, jiná délka
        Assert.Empty(Auto("all", "Deadpool", "Deadpool", Ver("Deadpool.avi", "SD", null), Ver("Deadpool.mkv", "1080p")));
        Assert.Empty(Auto("all", "Deadpool", "Deadpool", Ver("Deadpool.avi", "SD"), Ver("Deadpool.mkv", "1080p", null)));
        Assert.Empty(Auto("all", "Deadpool", "Deadpool", Ver("Deadpool.avi", null), Ver("Deadpool.mkv", "1080p")));
        Assert.Empty(Auto("all", "Deadpool", "Deadpool", Ver("Deadpool.avi", "SD", 114), Ver("Deadpool.mkv", "1080p")));
        // něco podezřelého v duplicitě = Jellyfin nejspíš míchá různé filmy → celé ručně
        var wrong = Ver("Titanic (1997).avi", "SD");
        wrong.Suspect = "jiný film";
        Assert.Empty(Auto("all", "Deadpool", "Deadpool", wrong, Ver("Deadpool.avi", "SD"), Ver("Deadpool.mkv", "1080p")));
        // dva disky téhož filmu nejsou dvě verze
        Assert.Empty(Auto("all", "Obchodník se smrtí", "Lord of War", Ver("Lord of War cd1.avi", "SD", 60), Ver("Lord of War cd2.avi", "SD", 61)));
        Assert.Empty(Auto("all", "Obchodník se smrtí", "Lord of War", Ver("Lord of War (cd 1).avi", "SD", 60), Ver("Lord of War (cd 2).avi", "SD", 61)));
        Assert.Empty(Auto("all", "Obchodník se smrtí", "Lord of War", Ver("Lord of War (1. část).avi", "SD", 60), Ver("Lord of War (2. část).avi", "SD", 61)));
        Assert.Empty(Auto("all", "Relikvie smrti – část 1", "Deathly Hallows: Part 1", Ver("Relikvie smrti - část 1 (cd 1).avi", "SD", 73), Ver("Relikvie smrti - část 1 (cd 2).avi", "SD", 73)));
        Assert.Single(Auto("SD", "Relikvie smrti – část 1", "Deathly Hallows: Part 1", Ver("Relikvie smrti – část 1 (2010) - [1080p CZ].mp4", "SD", 146), Ver("Relikvie smrti - část 1.mkv", "4K", 146)));
    }

    // Skutečné případy z knihovny: Jellyfin dal pod „Na vlnách podivna" čtyři různé Piráty z Karibiku
    [Theory]
    [InlineData("Piráti z karibiku - Na Konci Světa.avi", "Piráti z Karibiku: Na vlnách podivna", "Pirates of the Caribbean: On Stranger Tides", false)]
    [InlineData("Piráti z Karibiku.avi", "Piráti z Karibiku: Na vlnách podivna", "Pirates of the Caribbean: On Stranger Tides", false)]
    [InlineData("Matrix Reloaded.avi", "Matrix", "The Matrix", false)]
    [InlineData("Matrix.avi", "Matrix Reloaded", "The Matrix Reloaded", false)]
    [InlineData("Rychle a zběsile.avi", "Rychle a zběsile 2", "2 Fast 2 Furious", false)]
    [InlineData("Harry Potter a Relikvie smrti - část 2.mkv", "Harry Potter a Relikvie smrti – část 1", "Harry Potter and the Deathly Hallows: Part 1", false)]
    [InlineData("Star.Wars.Episode.IV.avi", "Star Wars: Epizoda I – Skrytá hrozba", "Star Wars: Episode I - The Phantom Menace", false)]
    [InlineData("Mike i Dave sháněj holku (2016) - [1080p CZ].mp4", "Mike i Dave sháněj holku", "Mike and Dave Need Wedding Dates", true)]
    [InlineData("Harry Potter A Relikvie Smrti 1.mkv", "Harry Potter a Relikvie smrti – část 1", "Harry Potter and the Deathly Hallows: Part 1", false)] // chybí „část" → radši ručně
    [InlineData("Inception Počátek 2010 BRRip x264-AC3-720cz-eng.mkv", "Počátek", "Inception", true)]
    [InlineData("Počátek 2010 UHD.mkv", "Počátek", "Inception", true)]
    [InlineData("Black.Widow.2021.1080p.WEB-DL.CZ.mkv", "Black Widow", "Black Widow", true)]
    [InlineData("28 let pote.mkv", "28 let poté", "28 Years Later", true)]
    [InlineData("Auta 2 (2011) - [1080p CZ].avi", "Auta 2", "Cars 2", true)]
    [InlineData("Running Man.mkv", "Běžící muž", "The Running Man", true)]
    public void TitleMatchesExactly(string file, string name, string original, bool expected) =>
        Assert.Equal(expected, LibraryFiles.TitleMatches(LibraryFiles.Describe(new LibraryVersion { Path = "/Filmy/" + file }).Title, name, original));

    [Fact]
    public void AutoDeleteKeepsOtherMovieOfSeries()
    {
        const string Name = "Piráti z Karibiku: Na vlnách podivna", Original = "Pirates of the Caribbean: On Stranger Tides";
        var right = "Piráti z Karibiku - Na vlnách podivna.avi";
        Assert.Empty(Auto("all", Name, Original, Ver("Piráti z karibiku - Prokletí Černé perly.avi", "SD", 137), Ver("Piráti z Karibiku - Na vlnách podivna.mkv", "1080p", 137)));
        Assert.Empty(Auto("all", Name, Original, Ver(right, "SD", 137), Ver("Piráti z karibiku - Prokletí Černé perly.mkv", "1080p", 137))); // jiný film je ten lepší
        Assert.Equal([right], Auto("SD", Name, Original, Ver(right, "SD", 137), Ver("Piráti z Karibiku - Na vlnách podivna.mkv", "1080p", 137)));
    }

    // Plugin pojmenuje obě verze stejně („Aladin (2019) - [1080p CZ].mp4" × „.mkv") — titulky a .nfo jsou společné
    [Fact]
    public void DeleteVideoKeepsSidecarsOfRemainingVideo()
    {
        var dir = Path.Combine(Lib, "Aladin (2019)");
        Directory.CreateDirectory(dir);
        string F(string name)
        {
            var f = Path.Combine(dir, name);
            File.WriteAllText(f, "x");
            return f;
        }

        var worse = F("Aladin (2019) - [1080p CZ].mp4");
        string[] keep = [F("Aladin (2019) - [1080p CZ].mkv"), F("Aladin (2019) - [1080p CZ].cs.srt"), F("Aladin (2019) - [1080p CZ].nfo")];
        Assert.Equal([worse], LibraryFiles.DeleteVideo(worse, [Lib]));
        Assert.All(keep, f => Assert.True(File.Exists(f)));

        // „Film.avi" vedle „Film.CZ.mkv": „Film.CZ.srt" patří té druhé, „Film.srt" mazané
        var plain = F("Film.avi");
        var own = F("Film.srt");
        string[] other = [F("Film.CZ.mkv"), F("Film.CZ.srt")];
        Assert.Equal([plain, own], LibraryFiles.DeleteVideo(plain, [Lib]));
        Assert.All(other, f => Assert.True(File.Exists(f)));
    }

    // Argo, Bohemian Rhapsody: po smazání horší verze přibyla další a v Duplicitách se už nikdy neukázala
    [Fact]
    public void DuplicateResolvedByDeleteReopens()
    {
        static Suggestion Dup(string status, string? note, params string[] files) => new()
        {
            Id = "dup:1", Kind = "duplicate", Title = "Argo", Status = status, Note = note, Versions = [.. files.Select(f => new LibraryVersion { Path = f })],
        };
        var found = Dup("new", null, "Argo.mkv", "Argo.mp4");
        Assert.True(SuggestionStore.Reopens(Dup("done", "Smazáno horších verzí: 1", "Argo.mkv"), found));
        Assert.True(SuggestionStore.Reopens(Dup("done", "🧹 Automaticky smazáno 22. 12. 2026 7:53: SD Argo.avi; zůstává 1080p Argo.mkv", "Argo.mkv"), found));
        Assert.False(SuggestionStore.Reopens(Dup("done", "Smazáno verzí: 1", "Argo.mkv"), Dup("new", null, "Argo.mkv"))); // nic nepřibylo
        Assert.False(SuggestionStore.Reopens(Dup("done", "Smazáno verzí: 1; ponecháno 2 verzí", "Argo.mkv", "Argo 4K.mkv"), found)); // nechal sis víc verzí
        Assert.False(SuggestionStore.Reopens(Dup("done", "Vyřazeno: Argo.mp4", "Argo.mkv"), found)); // „tohle je jiný film"
        Assert.False(SuggestionStore.Reopens(Dup("rejected", "Smazáno verzí: 1", "Argo.mkv"), found));

        // 🧹 smí jen na nové a znovu otevřené
        Assert.True(SuggestionStore.AllowsAutoDelete(null, found));
        Assert.True(SuggestionStore.AllowsAutoDelete(Dup("new", null, "Argo.mkv", "Argo.mp4"), found));
        Assert.True(SuggestionStore.AllowsAutoDelete(Dup("done", "Smazáno verzí: 1", "Argo.mkv"), found));
        Assert.False(SuggestionStore.AllowsAutoDelete(Dup("new", "Vyřazeno: Argo.mp4", "Argo.mkv", "Argo.avi"), found));
        Assert.False(SuggestionStore.AllowsAutoDelete(Dup("done", "Smazáno verzí: 1; ponecháno 2 verzí", "Argo.mkv", "Argo 4K.mkv"), found));
        Assert.False(SuggestionStore.AllowsAutoDelete(Dup("rejected", null, "Argo.mkv", "Argo.mp4"), found));

        // uložení: znovu otevřená drží záznam, co se smazalo dřív; vyřízená 🧹 se uloží rovnou jako vyřízená
        var store = new SuggestionStore(Path.Combine(_root, "dup.json"), _ => { });
        store.Merge([Dup("done", "🧹 Automaticky smazáno: SD Argo.avi", "Argo.mkv")], ["duplicate"]);
        Assert.Equal("done", store.Get("dup:1")!.Status);
        store.Merge([found], ["duplicate"]);
        Assert.Equal("new", store.Get("dup:1")!.Status);
        Assert.Contains("SD Argo.avi", store.Get("dup:1")!.Note);
        store.Merge([Dup("new", null, "Argo.mkv", "Argo.mp4")], ["duplicate"]);
        Assert.Contains("SD Argo.avi", store.Get("dup:1")!.Note); // ani další kontrola záznam nezahodí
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
