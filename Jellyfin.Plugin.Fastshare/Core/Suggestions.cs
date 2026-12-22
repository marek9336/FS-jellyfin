using System.Text.Json;

namespace Jellyfin.Plugin.Fastshare.Core;

/// <summary>Jeden soubor filmu v knihovně (u filmu ve víc verzích jich je víc).</summary>
public class LibraryVersion
{
    /// <summary>ID položky Jellyfinu, ke které soubor patří (u sloučených verzí každá svoje).</summary>
    public string ItemId { get; set; } = string.Empty;

    /// <summary>
    /// Položka Jellyfinu, pod kterou soubor visí. Víc verzí se stejným vlastníkem = Jellyfin je sloučil do
    /// jednoho filmu (stejná složka nebo „Sloučit verze"); oddělit je jde jen přesunem do vlastní složky.
    /// </summary>
    public string? OwnerId { get; set; }

    public string Path { get; set; } = string.Empty;

    /// <summary>Jazyky zvuku a titulků (CZ/EN/…) — z Jellyfinu (stopy), jinak z názvu souboru.</summary>
    public List<string> AudioLangs { get; set; } = new();

    public List<string> SubLangs { get; set; } = new();

    public long SizeBytes { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    /// <summary>SD / 720p / 1080p / 4K (podle rozlišení videa), null = neznámé.</summary>
    public string? Quality { get; set; }

    /// <summary>Datový tok v bitech/s (velikost / délka), když je délka známá.</summary>
    public long? Bitrate { get; set; }

    /// <summary>Délka videa v sekundách.</summary>
    public int? DurationSec { get; set; }

    /// <summary>
    /// Soubor podle svého názvu nesedí k položce (Jellyfin ho špatně identifikoval: „Titanic (1997)"
    /// jako verze Thora, „05x01" jako S01E02). Taková verze se nikdy předem nezaškrtne ke smazání.
    /// </summary>
    public string? Suspect { get; set; }

    /// <summary>Délka se od nejlepší verze liší o víc než 5 minut (prodloužená / zkrácená verze).</summary>
    public string? LengthNote { get; set; }

    /// <summary>Řada a díl podle názvu souboru (oprava čísla dílu).</summary>
    public int? FileSeason { get; set; }

    public int? FileEpisode { get; set; }

    /// <summary>Díl neočíslovaný Jellyfinem: název odhadnutého dílu z TMDb a zda je odhad jistý (jde do hromadného zařazení).</summary>
    public string? FileEpisodeName { get; set; }

    public bool FileGuessSure { get; set; }

    /// <summary>Název a rok podle názvu souboru (pro identifikaci špatně zařazeného souboru).</summary>
    public string? FileTitle { get; set; }

    public int? FileYear { get; set; }
}

/// <summary>Kandidát ke stažení z Fastshare.</summary>
public class SuggestedFile
{
    public string FileId { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public string DownloadUrl { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public int? DurationSec { get; set; }

    public string? Quality { get; set; }

    public string? Language { get; set; }

    /// <summary>Proč zrovna tenhle („CZ · 1080p · 2,1 GB · HEVC (skóre 345)").</summary>
    public string? Reason { get; set; }
}

/// <summary>
/// Návrh ze záložky Navržené. Klíč (`Id`) je stabilní — „up:&lt;film&gt;", „dup:&lt;film&gt;", „id:&lt;položka&gt;" —
/// takže odmítnutý návrh se při další kontrole knihovny nevrátí.
/// </summary>
public class Suggestion
{
    public string Id { get; set; } = string.Empty;

    /// <summary>"upgrade" (lepší verze), "duplicate" (víc verzí), "identify" (bez metadat), "episode" (díl seriálu).</summary>
    public string Kind { get; set; } = "upgrade";

    /// <summary>Hlavní položka filmu v Jellyfinu.</summary>
    public string ItemId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? OriginalTitle { get; set; }

    public int? Year { get; set; }

    /// <summary>Verze v knihovně, nejlepší první.</summary>
    public List<LibraryVersion> Versions { get; set; } = new();

    /// <summary>Duplicita: horší verze, které navrhuji smazat (cesty z <see cref="Versions"/>).</summary>
    public List<string> DeletePaths { get; set; } = new();

    /// <summary>Lepší verze na Fastshare (upgrade, nebo duplicita pod 1080p). null = nic nenašel.</summary>
    public SuggestedFile? Candidate { get; set; }

    // ── Díl seriálu ───────────────────────────────────────────────
    public string? SeriesId { get; set; }

    public string? SeriesName { get; set; }

    public int? Season { get; set; }

    public int? Episode { get; set; }

    /// <summary>Kvalita, na kterou se seriál sjednocuje (převažující kvalita jeho dílů).</summary>
    public string? TargetQuality { get; set; }

    /// <summary>Chybějící díl: název dílu z TMDb a datum premiéry.</summary>
    public string? EpisodeName { get; set; }

    public DateTime? PremiereDate { get; set; }

    /// <summary>Kam díl uložit (složka řady seriálu v knihovně).</summary>
    public string? TargetDir { get; set; }

    /// <summary>Bez metadat: co se vyčetlo z názvu souboru (název a rok pro hledání v TMDb).</summary>
    public string? GuessTitle { get; set; }

    public int? GuessYear { get; set; }

    /// <summary>"new" | "done" | "rejected".</summary>
    public string Status { get; set; } = "new";

    /// <summary>Co se s návrhem stalo („zařazeno ke stažení, starý soubor se po stažení smaže").</summary>
    public string? Note { get; set; }

    /// <summary>Jazyková verze chybějícího dílu („EN+CZtit"), null = hlavní.</summary>
    public string? Variant { get; set; }

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public DateTime? DecidedUtc { get; set; }
}

/// <summary>Přehled seriálu: kolik dílů je v jaké kvalitě a na co se sjednocuje.</summary>
public class SeriesSummary
{
    public string SeriesId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int Episodes { get; set; }

    /// <summary>Jazykové verze, které seriál chce (null = výchozí z Nastavení).</summary>
    public List<string>? Variants { get; set; }

    /// <summary>Stav podle TMDb (metadata Jellyfinu): „Ended" (ukončený), „Continuing" (běží), null = neznámý.</summary>
    public string? SeriesStatus { get; set; }

    /// <summary>Kvalita → počet dílů (podle nejlepší verze dílu).</summary>
    public Dictionary<string, int> Qualities { get; set; } = new();

    /// <summary>Na co se sjednocuje: převažující kvalita, nebo ručně zvolená.</summary>
    public string Target { get; set; } = "1080p";

    public bool TargetIsManual { get; set; }

    /// <summary>Dílů ve víc verzích.</summary>
    public int MultiVersion { get; set; }

    /// <summary>Chybějících odvysílaných dílů (podle TMDb, které eviduje Jellyfin). null = Jellyfin je neeviduje.</summary>
    public int? Missing { get; set; }

    /// <summary>U seriálu se chybějící díly hledají na Fastshare (zapíná uživatel).</summary>
    public bool FindMissing { get; set; }

    /// <summary>Kolik místa uvolní smazání horších verzí dílů.</summary>
    public long SavingsBytes { get; set; }

    /// <summary>TMDb ID seriálu — stejné ID u dvou seriálů = tentýž seriál ve dvou složkách.</summary>
    public string? TmdbId { get; set; }

    public string? OriginalTitle { get; set; }

    /// <summary>Složky, ve kterých díly seriálu leží.</summary>
    public List<string> Folders { get; set; } = new();
}

/// <summary>Stav kontroly knihovny pro GUI.</summary>
public class AdvisorStatus
{
    public bool Running { get; set; }

    public int Done { get; set; }

    public int Total { get; set; }

    public string? Phase { get; set; }

    public DateTime? LastRunUtc { get; set; }

    public string? LastResult { get; set; }
}

/// <summary>Uložené návrhy + kdy se u filmu naposledy hledala lepší verze (ať se 880 filmů nehledá pokaždé).</summary>
public class SuggestionState
{
    public List<Suggestion> Items { get; set; } = new();

    /// <summary>ID filmu → kdy se naposledy hledala lepší verze (i když nic nenašel).</summary>
    public Dictionary<string, DateTime> UpgradeCheckedUtc { get; set; } = new();

    public DateTime? LastRunUtc { get; set; }

    public string? LastResult { get; set; }

    /// <summary>Kontrola rozběhnutá a nedokončená (restart Jellyfinu) — po startu pokračovat.</summary>
    public bool RunPending { get; set; }

    /// <summary>Seriály, u kterých se chybějící díly hledají na Fastshare.</summary>
    public HashSet<string> SeriesFindMissing { get; set; } = new();

    /// <summary>Ručně zvolená cílová kvalita seriálu (ID seriálu → kvalita).</summary>
    public Dictionary<string, string> SeriesTarget { get; set; } = new();

    /// <summary>Jazykové verze seriálu (seriál → „CZ", „EN+CZtit"…); chybí = výchozí z Nastavení.</summary>
    public Dictionary<string, List<string>> SeriesLangs { get; set; } = new();

    public List<SeriesSummary> Series { get; set; } = new();
}

/// <summary>Persistentní návrhy (JSON, atomický zápis jako fronta).</summary>
public sealed class SuggestionStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly string _file;
    private readonly Action<string> _log;
    private readonly object _lock = new();
    private SuggestionState _state = new();

    public SuggestionStore(string file, Action<string> log)
    {
        _file = file;
        _log = log;
        try
        {
            if (File.Exists(file))
            {
                _state = JsonSerializer.Deserialize<SuggestionState>(File.ReadAllText(file)) ?? new SuggestionState();
            }
        }
        catch (Exception ex)
        {
            _log($"návrhy: stav se nepodařilo načíst ({ex.Message}), začínám znovu");
        }
    }

    public List<Suggestion> GetAll()
    {
        lock (_lock)
        {
            return _state.Items.Select(Clone).ToList();
        }
    }

    public Suggestion? Get(string id)
    {
        lock (_lock)
        {
            var s = _state.Items.FirstOrDefault(i => i.Id == id);
            return s == null ? null : Clone(s);
        }
    }

    /// <summary>
    /// Výsledek kontroly: nové návrhy přidá, existující „new" aktualizuje (kandidát, verze), rozhodnuté
    /// (done/rejected) nechá být. „new" návrhy, které už neplatí (duplicita smazána ručně, film
    /// identifikován), z kontrolovaných druhů odebere.
    /// </summary>
    public void Merge(IReadOnlyCollection<Suggestion> found, IReadOnlyCollection<string> kindsChecked)
    {
        lock (_lock)
        {
            var byId = _state.Items.ToDictionary(i => i.Id);
            foreach (var s in found)
            {
                if (byId.TryGetValue(s.Id, out var old))
                {
                    if (old.Status == "new")
                    {
                        s.CreatedUtc = old.CreatedUtc;
                        s.Candidate ??= old.Candidate; // kandidát z dřívějška, když se teď nehledalo
                        s.Note ??= old.Note; // „🧹 Automaticky smazáno…" ať zůstane vidět
                        _state.Items[_state.Items.IndexOf(old)] = s;
                    }
                    else if (Reopens(old, s))
                    {
                        // Poznámku už může mít od 🧹; co smazal dřív, ať zůstane dohledatelné
                        s.Note ??= (s.Versions.Any(v => v.Suspect != null) ? "Znovu: přibyl soubor, který k dílu nesedí" : "Znovu: k filmu přibyla další verze")
                            + (old.Note?.Contains(AutoDeletedMark, StringComparison.Ordinal) == true ? " (dřív: " + old.Note + ")" : string.Empty);
                        _state.Items[_state.Items.IndexOf(old)] = s;
                    }
                }
                else
                {
                    _state.Items.Add(s);
                }
            }

            var foundIds = found.Select(f => f.Id).ToHashSet();
            _state.Items.RemoveAll(i => i.Status == "new" && kindsChecked.Contains(i.Kind) && !foundIds.Contains(i.Id));
            SaveLocked();
        }
    }

    /// <summary>
    /// Vyřízený návrh dílu / duplicity se vrátí, když v něm přibyl soubor, který k položce nesedí (Jellyfin ho čísluje jinak
    /// než jeho název) — po „Zařadit jako" do špatné složky (Bořiči mýtů) se jinak nová chyba nikdy neukázala.
    /// Vrátí se i duplicita filmu vyřízená smazáním (ručně nebo 🧹), když k té jediné zbylé verzi přibude další — jinak by se nová
    /// duplicita nikdy neukázala (Argo, Bohemian Rhapsody). Co sis nechal ve víc verzích nebo z návrhu vyřadil, zůstává vyřízené.
    /// Odmítnutý návrh zůstává odmítnutý.
    /// </summary>
    public static bool Reopens(Suggestion old, Suggestion found)
    {
        if (old.Status != "done" || found.Kind is not ("episode" or "duplicate"))
        {
            return false;
        }

        var added = found.Versions.Where(v => old.Versions.All(o => o.Path != v.Path)).ToList();
        return added.Any(v => v.Suspect != null)
            || (found.Kind == "duplicate" && found.Versions.Count > 1 && added.Count > 0 && ResolvedByDelete(old));
    }

    /// <summary>Vyřízeno smazáním ostatních verzí — pozná se podle poznámky, kterou k tomu plugin zapisuje.</summary>
    private static bool ResolvedByDelete(Suggestion s) =>
        s.Versions.Count == 1 && s.Note != null
        && (s.Note.StartsWith("Smazáno", StringComparison.Ordinal) || s.Note.Contains(AutoDeletedMark, StringComparison.Ordinal));

    /// <summary>
    /// Smí 🧹 na nalezenou duplicitu sáhnout? Na novou ano; na rozhodnutou ne, leda se po smazání znovu otevřela.
    /// Kde jsi soubor vyřadil nebo oddělil jako jiný film, tam nikdy — Jellyfin ho může mít pod stejným filmem dál.
    /// </summary>
    public static bool AllowsAutoDelete(Suggestion? old, Suggestion found) =>
        old == null
        || (old.Status == "new" && old.Note?.StartsWith("Vyřazeno", StringComparison.Ordinal) != true
            && old.Note?.StartsWith("Odděleno", StringComparison.Ordinal) != true)
        || Reopens(old, found);

    /// <summary>Značka v poznámce u duplicity, kde plugin horší verzi smazal sám.</summary>
    public const string AutoDeletedMark = "🧹";

    /// <summary>
    /// Průběžné uložení jednoho návrhu během kontroly (ať se nalezené lepší verze neztratí, když
    /// se dlouhá kontrola přeruší). Rozhodnutý návrh nepřepíše.
    /// </summary>
    public void Upsert(Suggestion s)
    {
        lock (_lock)
        {
            var old = _state.Items.FirstOrDefault(i => i.Id == s.Id);
            if (old == null)
            {
                _state.Items.Add(s);
            }
            else if (old.Status == "new")
            {
                s.CreatedUtc = old.CreatedUtc;
                _state.Items[_state.Items.IndexOf(old)] = s;
            }
            else
            {
                return;
            }

            SaveLocked();
        }
    }

    public void Update(string id, Action<Suggestion> mutate)
    {
        lock (_lock)
        {
            var s = _state.Items.FirstOrDefault(i => i.Id == id);
            if (s != null)
            {
                mutate(s);
                SaveLocked();
            }
        }
    }

    public DateTime? UpgradeChecked(string movieId)
    {
        lock (_lock)
        {
            return _state.UpgradeCheckedUtc.TryGetValue(movieId, out var t) ? t : null;
        }
    }

    public void MarkUpgradeChecked(string movieId)
    {
        lock (_lock)
        {
            _state.UpgradeCheckedUtc[movieId] = DateTime.UtcNow;
            SaveLocked();
        }
    }

    public (DateTime? LastRunUtc, string? LastResult) LastRun
    {
        get { lock (_lock) { return (_state.LastRunUtc, _state.LastResult); } }
    }

    public void SetLastRun(string result)
    {
        lock (_lock)
        {
            _state.LastRunUtc = DateTime.UtcNow;
            _state.LastResult = result;
            _state.RunPending = false;
            SaveLocked();
        }
    }

    public List<string>? SeriesVariants(string seriesId)
    {
        lock (_lock)
        {
            return _state.SeriesLangs.TryGetValue(seriesId, out var v) && v.Count > 0 ? v.ToList() : null;
        }
    }

    public void SetSeriesVariants(string seriesId, List<string>? variants)
    {
        lock (_lock)
        {
            if (variants == null || variants.Count == 0)
            {
                _state.SeriesLangs.Remove(seriesId);
            }
            else
            {
                _state.SeriesLangs[seriesId] = variants;
            }

            SaveLocked();
        }
    }

    public string? SeriesTarget(string seriesId)
    {
        lock (_lock)
        {
            return _state.SeriesTarget.TryGetValue(seriesId, out var q) ? q : null;
        }
    }

    /// <summary>Ručně zvolit cílovou kvalitu seriálu (null = zase převažující). Díly se pak prohledají znovu.</summary>
    public void SetSeriesTarget(string seriesId, string? quality, IEnumerable<string> episodeIds)
    {
        lock (_lock)
        {
            if (string.IsNullOrEmpty(quality))
            {
                _state.SeriesTarget.Remove(seriesId);
            }
            else
            {
                _state.SeriesTarget[seriesId] = quality;
            }

            foreach (var id in episodeIds)
            {
                _state.UpgradeCheckedUtc.Remove(id);
            }

            SaveLocked();
        }
    }

    public bool FindMissing(string seriesId)
    {
        lock (_lock)
        {
            return _state.SeriesFindMissing.Contains(seriesId);
        }
    }

    public void SetFindMissing(string seriesId, bool on)
    {
        lock (_lock)
        {
            if (on)
            {
                _state.SeriesFindMissing.Add(seriesId);
            }
            else
            {
                _state.SeriesFindMissing.Remove(seriesId);
            }

            SaveLocked();
        }
    }

    public List<SeriesSummary> Series
    {
        get { lock (_lock) { return _state.Series.ToList(); } }
        set { lock (_lock) { _state.Series = value; SaveLocked(); } }
    }

    public bool RunPending
    {
        get { lock (_lock) { return _state.RunPending; } }
        set { lock (_lock) { _state.RunPending = value; SaveLocked(); } }
    }

    private void SaveLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(_file);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_state, JsonOpts));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (Exception ex)
        {
            _log($"návrhy: uložení selhalo: {ex.Message}");
        }
    }

    private static Suggestion Clone(Suggestion s) =>
        JsonSerializer.Deserialize<Suggestion>(JsonSerializer.Serialize(s))!;
}
