# Fastshare pro Jellyfin

Plugin pro **Jellyfin 12**, který hledá soubory na [Fastshare.cloud](https://fastshare.cloud) a stahuje je
rovnou do knihovny filmů a seriálů. Běží celý uvnitř Jellyfinu — žádný další kontejner ani pomocná služba.

## Co umí

- **Hledání** na Fastshare (bez diakritiky, Fastshare s ní skoro nic nenajde — plugin ji odstraní sám).
  U každého souboru ukáže, co z názvu vyčetl: film/díl, rok, řadu a díl, kvalitu, dabing a titulky, kodek.
- **Zařazení do fronty** s možností opravit název, rok, řadu a díl, jak mají být v knihovně.
- **↗ Fastshare** u každého souboru (hledání, archivy, Jiné verze, fronta): otevře stránku souboru na webu Fastshare
  v nové záložce — komentáře, palce, náhledy; ověříš fake nebo jinou verzi dřív, než ji zařadíš. Odkaz je
  `fastshare.cloud/ID/slug`, slug z názvu (bez diakritiky, malými, vše kromě písmen/číslic/tečky → `-`); špatný slug
  web odmítne (HTTP 410), stejně jako smazaný soubor („Tento soubor již není dostupný“).
- **Souběžné stahování** (1–8 souborů najednou), navazování po výpadku (HTTP Range), kontrola, že přišel
  opravdu soubor (Fastshare bez přihlášení vrací prázdnou odpověď).
- **⛔ STOP** v hlavičce: okamžitě zastaví všechna stahování a jakékoli spojení na Fastshare (kontrola, hlídač, ruční
  hledání, přihlášení), dokud ho nepovolíš — pro jistotu při podezření na ban. Stažené části se po povolení navážou.
- **🎵 Hudba** (jen lokálně — nic se nehledá na internetu ani na Fastshare): duplicity (bajtově stejné soubory a ověřené kopie
  téže skladby ve stejné složce předem zaškrtnuté; stejná skladba na různých albech jen pro informaci), skladby bez tagů
  s odhadem interpreta / alba / roku / čísla / názvu z cesty („Interpret - Album (rok)/01 - Název.mp3“) k úpravě a zápisu,
  rozbitá diakritika v tagech (cp1250 čtené jako latin-1: „Tøi Sestry“ → „Tři Sestry“), nízký datový tok, smetí (.cda).
  Tagy se zapisují jen do Jellyfinu (soubory se nemění) a skladba se zamkne, ať ji sken nepřepíše. Mazání skladby nikdy
  nesmaže složku alba. ▶ přehrát, velikost a uvolněné místo u každé karty, řazení podle úspory.
- **Navržené**: 📂 *Projít knihovnu* = jen soubory na disku (duplicity, bez metadat, čísla dílů, filmy v seriálech, chybějící
  díly podle TMDb), na Fastshare se nic nehledá; 🔎 *Hledat verze na Fastshare* = totéž a pak hledání lepších a chybějících
  verzí po stropu a v okně. Rozběhnuté hledání průchod knihovnou nezastaví ani nezopakuje.
  Díly se ukládají vždy přímo do složky seriálu nebo do jeho složky řady (`Seriál/Season 05`) — z hlubší složky
  (`Seriál/Všechny série/1.Serie/Season 05`) by je Jellyfin očísloval podle vnější složky jako 1. řadu.
- **Fronta**: filmy před seriály, díly seriálu pohromadě (S01E01 → …), ⚡ přednost před vším; výběr víc položek
  (klepnutí / Ctrl, Shift rozsah, hlavička seriálu = celý seriál) a hromadně ⚡, nahoru, na konec, odebrat; nahoře
  přehled seriálů ve frontě (kolik dílů se vylepšuje na vyšší kvalitu, kolik chybějících). „⚡ Stahovat teď (mimo
  okno)" pustí celou frontu hned, po vyprázdnění se vrátí běžné okno.
  ⏫ *Upřednostnit seriál* (na který se právě díváš): díly před filmy i ostatními seriály, v časovém okně; přednost
  dostanou i díly, které hlídač přidá později.
  U každé položky srovnání s knihovnou: 💾 kolik náhrada ušetří (nebo o kolik zabere víc), ⬆ změna kvality,
  datový tok, ⏱ rozdíl délky, jazyk; nahoře souhrn (kolik náhrady uvolní, kolik přibude, bilance).
  💾 *Filmy podle úspory*: filmy nahrazující stávající soubor menším jdou mezi filmy první (nejvíc ušetří první),
  nové filmy a vylepšení bez úspory zůstanou za nimi, seriály se nehýbou.
- **⏱ Odhad fronty**: u stahování „začalo / hotovo ~", u čekajících „začne ~ / hotovo ~", nahoře „vše staženo ~" —
  s aktuálním nastavením (okno, souběh, ⚡, mimo okno, limit rychlosti, denní strop, pauza) a pořadím; přepočítá se
  při každém obnovení (po předběhnutí hned sedí). Rychlost = průměr posledních stažení.
- **Časová okna** — od–do, další okna („22-3,12-13") nebo rozvrh po dnech; volitelně přerušit rozjeté
  soubory na konci okna. „⚡ Stáhnout teď" okna obchází.
- **Volitelné limity**: společný limit rychlosti všech stahování, denní strop, minimální volné místo,
  pauza mezi soubory.
- **Hlídač**: seriál podle názvu → najde všechny díly a pro každý zařadí nejlepší soubor; film podle názvu
  a roku → zařadí, jakmile se objeví. Kontroluje periodicky a dohledává nové díly.
- **Preferovat menší soubor** (Nastavení): v nejvyšší povolené kvalitě co nejmenší soubor, ale aspoň zadaná velikost
  (film / díl zvlášť) — Full HD nemusí mít 5 GB, když stačí 2.
- **Automatický výběr** podle priorit: jazyk (CZ dabing > SK > EN, titulky), max. kvalita, **zvlášť max.
  velikost filmu a dílu seriálu**, max. datový tok, kodek, HDR/DV.
- **Archivy** (celé řady seriálů v `.rar` / `.zip` / `.7z`, i vícedílné `.partN.rar`, `.r00…`, `.7z.001…`):
  hledání přes API Fastshare vrací jen videa, archivy proto najdeš na webu Fastshare v záložce *Archivy*
  a odkaz(y) vložíš do pluginu (Hledání → 📎). Plugin stáhne všechny části, rozbalí je a díly roztřídí
  podle S01E02 / 1x02 v názvech; řadu bez označení vezme z názvu archivu („9. série"). Co nepozná,
  nechá ve skryté složce `.nerozpoznane` u seriálu. Zaheslované archivy neumí. Rozbaluje knihovnou
  SharpCompress, kterou má Jellyfin 12 sám — nic dalšího se neinstaluje.
- **Navržené** (kontrola knihovny — sama nic nestahuje, pokud to nezapneš, a maže jen 🧹 horší SD duplicity, jde vypnout):
  - *lepší verze*: film pod Full HD → najde 1080p na Fastshare, „Stáhnout" (volitelně **nahradit** —
    stará verze se smaže až po úspěšném stažení), „Stačí" (už nenavrhovat), „Smazat film",
  - 💾 *úspornější verze* (volitelně, Nastavení): stejná třída kvality, stejná délka (±5 min), preferovaný jazyk, aspoň
    minimální velikost a úspora aspoň 30 %; menší lepší / úspornější verzi jde volitelně stahovat automaticky,
  - 🧹 *horší verze duplicit mazat automaticky* (Nastavení, od 0.23): nikdy / **jen SD — výchozí** / do 720p / do 1080p / vždy.
    Dělá to kontrola knihovny (📂 Projít knihovnu, nebo sama po nastaveném počtu dní) u filmů, které jsou v knihovně
    víckrát, a jen když je jisté, že jde o tentýž film: název souboru odpovídá filmu, známá délka se liší nejvýš o 5 minut,
    lepší verze má zvuk v jazyce 1 a všechny jazyky té mazané a v duplicitě není nic podezřelého. Ostatní (jiný název,
    neznámá délka, DVD složka, díly seriálů) zůstane v Duplicitách k ručnímu smazání. „Vždy" maže i stejnou kvalitu a po
    automatickém stažení úspornější verze hned i tu starou (dřívější „…a automaticky nahradit"). Záznam: film ve
    ✔ Vyřízených („🧹 Automaticky smazáno…") a log Jellyfinu,
  - duplicita vyřízená smazáním se vrátí, když k filmu přibude další verze,
  - ▶ *Přehrát* u každého souboru (otevře ho v Jellyfinu v nové záložce — u divných názvů hned vidíš, co to je),
    📺 *Přesun do seriálů* u filmů a v Bez metadat (existující nebo nový seriál, řada/díl volitelně — jinak odhad po skenu),
  - 🗣 *jazyky seriálu*: hlavní verze (CZ) a další (EN + CZ titulky…) — díl bez některé verze je mezi chybějícími,
    hledá se v cílové kvalitě, jinak nejvyšší dostupné; jazyky souborů z Jellyfinu (🔊 zvuk, 💬 titulky), chtěné
    jazykové verze se v duplicitách nezaškrtávají; díly seriálů ve víc verzích jsou i v Duplicitách (i když je Jellyfin
    vede jako dvě samostatné položky se stejným SxxEyy),
  - seriály: 📋 *Všechny díly* (kontrola, u každého ✏️ Řada/díl a 📺 Jiný seriál), ✏️ *Identifikovat seriál* (Jellyfin
    přiřadil jiný seriál z TMDb), 📺 *Celý seriál do…*; u dílu 📺 *Jiný seriál* přesune soubor do složky jiného seriálu
    a číslo dílu pak plugin odhadne podle jeho dílů v TMDb,
  - 🔀 *Jiné verze* u lepší verze / chybějícího dílu: jedno ruční hledání, seznam verzí s velikostí a délkou proti tvému
    souboru („jen menší", „nejmenší první") a „Vybrat" — třeba 2GB Full HD místo 5GB; rozdíl délky nad 5 min je
    zvýrazněný (zkrácená / prodloužená verze); kandidát, který už je ve frontě nebo stažený, se ukáže a návrh se
    vyřídí sám („Stáhnout" ho k položce ve frontě připojí i s nahrazením),
  - *duplicity*: film ve víc verzích → nejlepší nechat, horší smazat, případně rovnou stáhnout Full HD,
  - *bez metadat*: z názvu souboru vyčte skutečný název a rok, najde ho v TMDb (vlastní „Identifikovat"
    Jellyfinu) a po potvrzení doplní plakát, herce a popis.
  - *seriály*: po seriálech — přehled kvalit dílů, cíl = převažující kvalita (nebo ručně „sjednotit na…"),
    díly pod cílem s nalezenou lepší verzí (hromadně „Stáhnout všech", nová verze jde do složky seriálu),
    díly ve víc verzích,
  - *chybějící díly*: eviduje je TMDb plugin Jellyfinu („Importovat chybějící epizody", v Navržených jde
    zapnout jedním tlačítkem); u seriálu se zapne „Dohledat chybějící" a díly se hledají v cílové kvalitě
    (když není, nejlepší nižší) a ukládají do složky řady,
  - u víc verzí se zaškrtne, které smazat (Harry Potter: smazat SD, nechat 4K i Full HD); délka u každé verze,
    jiná délka (prodloužená verze) se předem nezaškrtne,
  - špatně zařazené soubory (Jellyfin dal „Titanic (1997)" k Thorovi, „05x01" jako S01E02, „Saw 3" jako Saw 3D,
    různá čísla dílů série v jedné skupině, díl bez čísla „Černobyl E01") se označí ⚠️; „Zařadit jako S05E01"
    přesune díl do správné řady,
  - ruční oprava u každé verze, i když ji kontrola nepozná: ✏️ *Jiný film* (najít v TMDb, nebo oddělit do vlastní
    složky „Název (rok)/", když ho Jellyfin sloučil s jinými) a ✏️ *Řada/díl* (přesun a přejmenování na „Seriál - SxxEyy"),
  - díly, které Jellyfin neočísloval („comeback-22-koprovka", „Po stopách duchů XIII (9)", „Highschool_DxD_NeW_03",
    „S Homerem přijde zákon.avi"): odhad z čísla v názvu, římské řady, složky („2. série"), pořadí od začátku seriálu
    („Comeback-45" → S02E19) a podle názvu dílu z TMDb; jistý odhad (TMDb díl zná a název neodporuje) jde hromadně
    „🔧 Zařadit odhadnuté", nejistý jednotlivě,
  - přesuny běží na pozadí (mezi Filmy a Seriály se 4 GB kopírují minuty), kopie jde do skrytého souboru a každý
    soubor se přesouvá jen jednou — opakované kliknutí nic nezdvojí,
  - 🚚 díly seriálů ve Filmech → přesun do složky řady seriálu; stejný seriál ve dvou složkách → sloučit;
    smazání celého seriálu,
  - 🔎 *Hledat teď* u seriálu (a zapnutí „Dohledat chybějící") ho pošle na začátek fronty hledání; chybějící díl,
    který v cílové kvalitě není, se nabídne v nejlepší nižší — po stažení se dál hledá lepší verze,
  - 🎬 filmy ve složkách seriálů (neočíslovaný „díl" 70+ min, název nesedí k seriálu) → „Přesunout do Filmů"
    (`Filmy/Název (rok)/`); u každého dílu ruční „🎬 Je to film",
  - ✅ hotové seriály (podle TMDb ukončené, žádný díl nechybí, nic k vyřízení) dole ve sbalené sekci, u seriálů štítek
    🏁 ukončený / 📡 běží,
  - každé tlačítko hned zamkne a ukáže ⏳, výsledek (i „už běží" nebo chyba) vyskočí dole jako hláška,
  - automatická hledání jen v okně hodin (Nastavení, výchozí 1–7 h) s náhodným rozestupem ±25 %,
  - po výpadku Fastshare (HTTP 5xx, 429) kontrola po hodinové pauze sama pokračuje,
  - řazení: nalezená lepší verze první, nejvíc ušetří místa (u lepší verze: dnešní soubory − nový soubor, takže
    větší nový soubor jde dolů), nejvíc kopií, od nejhorší / nejlepší kvality,
    velikost, název.
  Kontrola běží na pozadí (jednou týdně, nebo tlačítkem), automatická hledání mají strop (výchozí 20/h);
  díly seriálů se hledají po seriálech (jeden dotaz „Mentalista" = až 200 souborů, nejvýš 5 stránek) — 150 chybějících
  dílů jsou 2 dotazy, ne 150;
  lepší verze se u položky hledá znovu po 30 dnech, po restartu Jellyfinu kontrola pokračuje.
- Pojmenování podle Jellyfinu: `Filmy/Název (rok)/Název (rok) - [1080p CZ].mkv`,
  `Seriály/Název/Season 01/Název - S01E02 - [1080p CZ].mkv`; duplicity ve stejné kvalitě se nestahují.

## Instalace

1. Jellyfin → Nástěnka → Pluginy → Repozitáře → přidat:
   `https://raw.githubusercontent.com/marek9336/FS-jellyfin/main/manifest.json`
2. Katalog → **Fastshare** → nainstalovat, restartovat Jellyfin.
3. V boční liště nástěnky **Fastshare** → Nastavení: jméno a heslo k Fastshare, cesty ke knihovnám
   (cesty uvnitř kontejneru Jellyfinu).

Heslo Jellyfin ukládá do konfigurace pluginu (`/config/plugins/configurations/`) jako čitelný text.

## 🎬 Katalog filmů (filmoteka)

Stránka bez přihlášení pro rodinu: všechny filmy z knihovny s plakáty, hledáním (název, originální název, herci,
režie — bez ohledu na diakritiku), řazením (název, nově přidané, rok, hodnocení, délka) a filtry (CZ dabing,
CZ titulky, rok, délka, hodnocení, kvalita, žánry). Na kartě je dabing a kvalita (4K / Full HD / HD 720p / SD),
detail ukáže popis, herce a jak film najít v Jellyfinu v televizi. Volby si stránka pamatuje v prohlížeči.

- Zapíná se v Nastavení → „🎬 Katalog filmů pro rodinu“ (výchozí vypnuto; vypnutý = 404).
- Adresa `…/Plugins/Fastshare/Katalog`, data `…/Katalog/Data` (seznam se drží 10 min v paměti). Plakáty bere
  přímo z Jellyfinu (`/Items/ID/Images/Primary`).
- Verze jednoho filmu (stejné TMDb) jsou jedna karta. Jazyk ze stop, u starších souborů bez jazyka z názvu souboru.
- Tatáž stránka běží i samostatně jako **filmotéka** (https://filmoteka.mb-it.cz, app na TrueNASu mimo Jellyfin,
  data z Jellyfin API): stránka pozná, že není pod `/Plugins/Fastshare/Katalog`, a bere `data.json` a `plakat/ID`
  od svého serveru. Nasazení a server jsou mimo toto repo (Markova infrastruktura).

## Vývoj

```bash
dotnet test                       # čtečka názvů, výběr, stahování proti lokálnímu serveru
dotnet publish Jellyfin.Plugin.Fastshare -c Release -o publish
```

Vydání: tag `vX.Y.Z` → GitHub Actions spustí testy, sestaví zip, vytvoří release a doplní `manifest.json`.

`samples/` jsou skutečné odpovědi hledání Fastshare (20. 10. 2026), na kterých se ladí čtečka názvů.

## Co nejde

- **Řazení podle lajků**: Fastshare palce nahoru eviduje a web podle nich řadí, ale API (to samé, co
  používá oficiální Kodi doplněk) je nevrací a webové hledání je chráněné tokenem z JavaScriptu.
  Plugin ho obcházet nebude — kdyby Fastshare hodnocení přidal do API, doplní se.

