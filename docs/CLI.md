# AGSTranslate – Kommandozeile

*English version: [en/CLI.md](en/CLI.md)*

`AGSTranslate` kann alles, was man für eine AGS-Übersetzung braucht, ohne grafische Oberfläche:
Spiel prüfen, Texte herausholen, Übersetzung aktualisieren, TRA erstellen und zurückwandeln, Fonts
auflisten und exportieren. Damit lassen sich auch wiederholbare Abläufe in Skripten bauen.

Die grafischen Programme (Translator und Font-Editor) beschreibt die [Anleitung](Anleitung.md).

## Inhalt

1. [Installation und Aufruf](#1-installation-und-aufruf)
2. [Überblick](#2-überblick)
3. [Befehle](#3-befehle)
   - [info](#info--spiel-prüfen)
   - [extract](#extract--texte-aus-dem-spiel-holen)
   - [merge](#merge--übersetzung-auf-den-aktuellen-spielstand-bringen)
   - [trs2tra](#trs2tra--tra-für-das-spiel-erstellen)
   - [tra2trs](#tra2trs--tra-zurück-in-eine-trs)
   - [fonts](#fonts--fonts-auflisten-und-exportieren)
   - [sprites / spritepatch](#sprites--spritepatch--bilder-exportieren-und-patchen)
   - [check](#check--übersetzung-prüfen)
   - [install / uninstall](#install--uninstall--in-den-spielordner-installieren)
   - [pack](#pack--spielerpaket-erstellen)
   - [translate](#translate--leere-einträge-maschinell-übersetzen)
   - [mcp](#mcp--als-mcp-server-für-ki-programme)
   - [Umwandlung aus CSV/TSV/PO](#umwandlung-aus-csvtsvpo-alte-form)
4. [Kodierung: --8bit und --utf8](#4-kodierung---8bit-und---utf8)
5. [Warnungen verstehen](#5-warnungen-verstehen)
6. [Rückgabewerte und Fehlermeldungen](#6-rückgabewerte-und-fehlermeldungen)
7. [Das TRS-Format](#7-das-trs-format)
8. [Typische Abläufe](#8-typische-abläufe)
9. [Skripte](#9-skripte)
10. [Häufige Fragen](#10-häufige-fragen)

---

## 1. Installation und Aufruf

### Aus dem Quellcode starten

Benötigt das [.NET SDK](https://dotnet.microsoft.com/download) (9 oder neuer):

```bash
dotnet run --project AGSTranslate -- info "Unavowed/Unavowed.exe"
```

Alles nach `--` geht an AGSTranslate. Das ist bequem zum Ausprobieren, baut aber bei jedem Aufruf
neu. Für häufige Nutzung besser einmal bauen:

```bash
dotnet build AGSTranslate -c Release
dotnet AGSTranslate/bin/Release/net9.0/AGSTranslate.dll info "Unavowed/Unavowed.exe"
```

### Als einzelne Programmdatei

Mit `dotnet publish` entsteht eine einzelne Datei, die ohne installiertes .NET läuft:

```bash
# Linux
dotnet publish AGSTranslate/AGSTranslate.csproj -c Release -r linux-x64 \
    --self-contained -p:PublishSingleFile=true -o publish/linux
# Windows
dotnet publish AGSTranslate/AGSTranslate.csproj -c Release -r win-x64 \
    --self-contained -p:PublishSingleFile=true -o publish/windows
```

Danach `publish/linux/AGSTranslate` bzw. `publish\windows\AGSTranslate.exe` direkt aufrufen (rund
70 MB, weil die .NET-Laufzeit enthalten ist). Ohne `--self-contained` wird die Datei klein, braucht
aber ein installiertes .NET.

In den Beispielen unten steht einfach `AGSTranslate`.

### Spieldatei angeben

Überall, wo `<spiel>` steht, kann man angeben:

- die **Spiel-EXE** (Spieldaten an die EXE angehängt, oder eine EXE, neben der eine `.ags` liegt –
  typisch für Steam/GOG),
- die **`.ags`-Datei**,
- eine lose **`game28.dta`** (bzw. `ac2game.dta` bei sehr alten Spielen).

Pfade mit Leerzeichen in Anführungszeichen setzen.

## 2. Überblick

```
AGSTranslate info <spiel>                        Titel, ID, AGS-Version, Kodierung
AGSTranslate extract <spiel> [aus.trs]           Alle Texte des Spiels in eine TRS
AGSTranslate merge <spiel> <alt.trs|tra> <aus.trs>
                                                 Übersetzung auf den aktuellen Spielstand bringen
AGSTranslate trs2tra <spiel> <ein.trs> <aus.tra> TRA für das Spiel erstellen (mit Font-Prüfung)
AGSTranslate tra2trs <ein.tra> <aus.trs> [spiel] TRA zurück in eine TRS
AGSTranslate fonts <spiel> [ordner]              Fonts auflisten; mit Ordner: exportieren
AGSTranslate sprites <spiel> [ordner] [--min BxH] [--numbers 1,5-9]
                                                 Sprites (Bilder) auflisten; mit Ordner: als PNG
AGSTranslate rooms <spiel> [ordner] [--numbers 1,5-9]
                                                 Raumhintergründe auflisten; mit Ordner: als PNG
AGSTranslate spritepatch <spiel> <png-ordner> <ausgabe>
                                                 Patch aus geänderten PNGs bauen (Sprites und Räume)
AGSTranslate check <spiel> <ein.trs|tra> [glossar.txt] [--spell de] [--languagetool url]
                                                 Übersetzung prüfen: Platzhalter, Einheitlichkeit,
                                                 Glossar, Textbreite in GUI-Buttons, Rechtschreibung
AGSTranslate install <spiel> <ein.tra> [fonts...] [--force]
                                                 TRA, Fonts, Sprite-Patch und Räume in den Spielordner (mit Sicherung)
AGSTranslate uninstall <spiel>                   Letzte Installation rückgängig machen
AGSTranslate pack <spiel> <ein.tra> <aus.zip> [fonts...]
                                                 Zip für Spieler mit Installationsskripten
AGSTranslate translate <ein.trs|tra> <aus.trs> [--service google|deepl|claude] [--from en] [--to de]
                       [--informal|--formal] [--glossary datei] [--model claude-modell]
                                                 Leere Einträge maschinell übersetzen
AGSTranslate <spiel> <ein.csv|tsv|po|trs> <aus.tra>
                                                 Umwandlung in eine TRA (alte Form)

Optionen: --8bit  TRS/TRA in der 8-Bit-Codepage des Spiels schreiben (läuft überall)
          --utf8  TRS/TRA als UTF-8 schreiben (AGS 3.6+; bei 8-Bit-Spielen nur Windows)
          --context  extract, merge: zusätzlich <aus>.context.json mit Sprecher und Herkunft
```

Ohne Argumente (oder mit falschen) zeigt AGSTranslate diese Hilfe und beendet sich mit Code 1.

Ausgaben:
- normale Meldungen auf **stdout**,
- Fortschritt (`Reading rooms...`), Warnungen (`Warning: ...`) und Fehler (`Error: ...`) auf
  **stderr**. So kann man die Ausgabe umleiten, ohne Warnungen zu verlieren.

## 3. Befehle

### info – Spiel prüfen

```bash
AGSTranslate info <spiel>
```

Zeigt, um welches Spiel es sich handelt und wie es Texte speichert. Der erste Befehl bei einem
neuen Spiel.

```
$ AGSTranslate info Unavowed/Unavowed.exe
Title:       Unavowed
Game ID:     156899796
AGS version: 3.6.1.35
Encoding:    8-bit, codepage 1252
Game data:   /home/.../Unavowed/unavowed.ags
```

| Zeile | Bedeutung |
|---|---|
| Title / Game ID | Werden in jede TRA geschrieben. Das Spiel lädt nur TRAs mit passender ID. |
| AGS version | Engine-Version. **UTF-8-Übersetzungen erst ab 3.6.** |
| Encoding | Wie das Spiel selbst Texte speichert: `UTF-8` oder `8-bit, codepage N` (1252 = Westeuropa). Bestimmt, welche TRA-Kodierung passt ([Kapitel 4](#4-kodierung---8bit-und---utf8)). |
| Game data | Nur wenn die Daten in einer anderen Datei liegen als angegeben (z.B. EXE + `.ags`). |

### extract – Texte aus dem Spiel holen

```bash
AGSTranslate extract <spiel> [aus.trs] [--8bit|--utf8] [--context]
```

Liest alle übersetzbaren Texte aus den Spieldaten und schreibt eine TRS mit leeren Übersetzungen.
Ohne `aus.trs` wird die Datei neben der Spieldatei angelegt (`Unavowed.trs`) – meist will man aber
einen eigenen Arbeitsordner angeben.

Mit `--context` entsteht zusätzlich `aus.context.json` neben der TRS: Für jeden Text stehen dort
Quelle, Raum/Skript/Dialog und – wenn erkennbar – die sprechende Figur (bzw. `(Display)` für
Erzähltext). Der Editor zeigt das als Spalte *Kontext*, wenn es in den Einstellungen eingeschaltet
ist ([Anleitung, Kapitel 17](Anleitung.md#17-kontext-wer-sagt-was)). Die TRS selbst bleibt unverändert.

```
$ AGSTranslate extract Unavowed/Unavowed.exe arbeit/unavowed.trs
Extracting texts from: Unavowed/Unavowed.exe
Game: Unavowed (AGS 3.6.1.35), 125 rooms
  Script          10279
  DialogOption     2515
  Gui                90
  CharacterName      63
  InventoryItem      53
  Hotspot           376
  RoomObject        196
  RoomScript       3865
17437 texts → arbeit/unavowed.trs
```

Gefunden werden:

| Quelle | Inhalt |
|---|---|
| Script | Texte aus den globalen Skripten und Dialogskripten (Sprechtexte, `Display`, ...) |
| DialogOption | Dialogoptionen (auch solche mit Leerzeichen am Ende) |
| Gui | Beschriftungen von Buttons, Labels, Listen in Menüs/GUIs |
| CharacterName / InventoryItem | Namen von Figuren und Gegenständen (in voller Länge) |
| Hotspot / RoomObject | Namen von Hotspots und Objekten in allen Räumen |
| RoomScript | Texte aus den Raumskripten |

Jeder Text kommt nur einmal vor. Texte ohne Buchstaben (`...`, `&12 ...`) werden ausgelassen,
ebenso Skript-Bezeichner und ähnliches, was kein Anzeigetext ist.

Spiele ab **AGS 2.5** liest das Tool strukturiert. Nur bei noch älteren Spielen sucht es Texte
heuristisch; das Ergebnis kann dann Lücken oder unsinnige Zeilen enthalten.

Die TRS bekommt die Kodierung des Spiels. Wie man sie bei Bedarf ändert, steht in
[Kapitel 4](#4-kodierung---8bit-und---utf8).

### merge – Übersetzung auf den aktuellen Spielstand bringen

```bash
AGSTranslate merge <spiel> <alt.trs|alt.tra> <aus.trs> [--8bit|--utf8] [--context]
```

`--context` schreibt wie bei `extract` die `aus.context.json` neu.

Holt die aktuellen Texte aus dem Spiel und überträgt die vorhandenen Übersetzungen darauf. Das
braucht man:

- nach einem **Spiel-Update**,
- wenn eine **alte Übersetzung** (z.B. mit einem älteren Tool erstellt) nicht alle Texte enthält,
- wenn man nur noch eine **TRA** hat (sie wird direkt gelesen).

```
$ AGSTranslate merge Unavowed/Unavowed.exe Unavowed/Deutsch.trs arbeit/Deutsch.trs
17437 texts in the game
  unchanged:            5724
  similar (spaces/&N):   164
  untranslated:        11549
  obsolete (kept):         0
Done → arbeit/Deutsch.trs
```

| Zeile | Bedeutung |
|---|---|
| unchanged | Originaltext identisch, Übersetzung übernommen. |
| similar | Originaltext unterscheidet sich nur in Leerzeichen am Rand oder im Voice-Präfix `&N`. Übersetzung übernommen; das Präfix der Übersetzung wird an das neue Original angepasst (`&32 Raus damit.` → `&40 Raus damit.`). |
| untranslated | Texte ohne Übersetzung – neu im Spiel oder bisher nicht erfasst. |
| obsolete (kept) | Übersetzte Zeilen, deren Original es im Spiel nicht mehr gibt. Sie stehen am Ende der Datei (das Spiel ignoriert sie), damit nichts verloren geht. Bei Bedarf von Hand löschen. |

Die Ausgabedatei hat genau die Texte des Spiels in Spielreihenfolge. Die Einstellungen der alten
Übersetzung (Kodierung, Fonts, Sprache) bleiben erhalten, Spiel-ID und Titel kommen aus dem Spiel.

**Wichtig:** `aus.trs` nicht gleich `alt.trs` wählen, sondern eine neue Datei – so bleibt die alte
als Sicherung, bis man das Ergebnis geprüft hat.

### trs2tra – TRA für das Spiel erstellen

```bash
AGSTranslate trs2tra <spiel> <ein.trs> <aus.tra> [--8bit|--utf8]
```

Kompiliert die TRS in die TRA, die das Spiel lädt. Spiel-ID und Titel werden aus dem Spiel
übernommen. Danach prüft das Tool, ob die Fonts des Spiels alle Sonderzeichen der Übersetzung
darstellen können.

```
$ AGSTranslate trs2tra Unavowed/Unavowed.exe arbeit/Deutsch.trs arbeit/Deutsch.tra
Game: Unavowed  ID: 156899796  AGS 3.6.1.35
Entries in TRS: 17461 (translated: 5912)
Done → arbeit/Deutsch.tra (UTF-8)
```

- Nur übersetzte Zeilen kommen in die TRA; leere Übersetzungen zeigt das Spiel im Original.
- Die Kodierung (`UTF-8` oder `8-bit`) kommt aus der TRS (`//#Encoding=`) bzw. aus `--8bit`/`--utf8`.
- Der **Dateiname** ist der Name der Sprache im Spiel: `Deutsch.tra` → Sprache „Deutsch“.
- Die TRA in den Spielordner kopieren und die Sprache wählen (Setup des Spiels oder `acsetup.cfg`:
  `[language]` / `translation=Deutsch`).
- Warnungen siehe [Kapitel 5](#5-warnungen-verstehen).

### tra2trs – TRA zurück in eine TRS

```bash
AGSTranslate tra2trs <ein.tra> <aus.trs> [spiel] [--8bit|--utf8]
```

Wandelt eine kompilierte Übersetzung wieder in eine bearbeitbare TRS – z.B. wenn nur noch die TRA
vorhanden ist. Die TRS enthält nur die Zeilen, die in der TRA übersetzt sind; für eine vollständige
Liste danach `merge` verwenden (oder gleich `merge` mit der TRA aufrufen).

```
$ AGSTranslate tra2trs Unavowed/Deutsch.tra arbeit/alt.trs Unavowed/Unavowed.exe --utf8
Entries in TRA: 5748
Done → arbeit/alt.trs
```

Die Spieldatei ist optional, wird aber für **8-Bit-TRAs** empfohlen: die TRA speichert ihre
Codepage nicht, das Tool nimmt sonst 1252 an. Mit `--utf8` entsteht eine UTF-8-TRS, auch wenn die
TRA 8-Bit war (Umlaute werden dabei korrekt umgewandelt).

### fonts – Fonts auflisten und exportieren

```bash
AGSTranslate fonts <spiel> [ordner]
```

Listet alle Fonts so auf, wie die Engine sie lädt:

```
$ AGSTranslate fonts Unavowed/Unavowed.exe
  #  File           Kind Origin  Size Outline Chars  Name
  0  agsfnt0.ttf    TTF  folder    10 auto      122  Munro
  1  agsfnt1.ttf    TTF  folder    10 auto      156  LucasFan-Font
  2  agsfnt2.wfn    WFN  folder     1 auto      143
  4  agsfnt4.ttf    TTF  package   16 none     3007  Arial
  5  agsfnt5.ttf    TTF  folder    16 auto      448  BBSesque
  8  agsfnt8.ttf    TTF  folder    16 font 9    110  IsWasted
  ...
```

| Spalte | Bedeutung |
|---|---|
| # | Font-Nummer im Spiel |
| File | Dateiname (`agsfntN.ttf` oder `.wfn`; bei beiden gewinnt `.ttf`) |
| Kind | TTF (TrueType) oder WFN (Bitmap-Font) |
| Origin | `folder` = lose Datei im Spielordner (hat Vorrang), `package` = in der `.ags`/EXE |
| Size | Größe, in der der Font gezeichnet wird |
| Outline | `none`, `auto` (automatische Kontur) oder `font N` (Kontur mit einem anderen Font) |
| Chars | Anzahl der enthaltenen Zeichen |
| Name | Name des Fonts (nur TTF) |

Mit einem **Ordner** werden alle Font-Dateien **unverändert** dorthin kopiert:

```
$ AGSTranslate fonts Unavowed/Unavowed.exe arbeit/fonts
...
19 font files → arbeit/fonts
```

Der Spielordner ist als Ziel gesperrt (`Error: choose an output folder other than the game folder.`),
weil Dateien dort die Fonts des Spiels ersetzen würden. Vorhandene Dateien im Zielordner werden
überschrieben. Bearbeiten kann man die Fonts mit dem Font-Editor ([Anleitung](Anleitung.md#7-font-editor)).

### sprites / spritepatch – Bilder exportieren und patchen

```bash
AGSTranslate sprites <spiel> [ordner] [--min BxH] [--numbers 1,5,10-20]
AGSTranslate spritepatch <spiel> <png-ordner> <ausgabe>
```

Für Texte, die in Bilder gemalt sind (Briefe, Karten, Menüs). Ohne Ordner listet `sprites` alle
Sprites mit Nummer, Größe und Farbtiefe; mit Ordner speichert es sie als `spriteNNNNN.png`.
`--min 300x200` nimmt nur Bilder ab dieser Größe, `--numbers` nur die genannten Nummern.

`spritepatch` liest die PNGs im Ordner (Namen `sprite00042.png` oder `42.png`), nimmt nur die, die
sich vom Spiel unterscheiden, und schreibt `acsprset.spr` und `sprindex.dat` in den Ausgabeordner.
Installiert wird der Patch mit `install`, indem man den Ordner wie einen Font-Ordner angibt:

```
$ AGSTranslate sprites "Blackwell Legacy/Blackwell Legacy.ags" arbeit/bilder --min 300x150
62 sprites → arbeit/bilder
$ gimp arbeit/bilder/sprite00273.png
$ AGSTranslate spritepatch "Blackwell Legacy/Blackwell Legacy.ags" arbeit/bilder arbeit/patch
61 PNG files are the same as the game's sprites and were left out.
1 changed sprites (273)
$ AGSTranslate install "Blackwell Legacy/Blackwell Legacy.ags" arbeit/Deutsch.tra arbeit/fonts arbeit/patch
```

Alle Sprite-Dateien von AGS 2.x bis 3.6 (Version 4 bis 12), auch mit LZW-Kompression. Mehr im [Grafik-Editor](Grafik-Editor.md).

**Raumhintergründe** (Schilder, Plakate) gehen genauso: `AGSTranslate rooms <spiel> <ordner>`
speichert sie als `room075-bg1.png` (`bg1` ist der Haupthintergrund, Räume können bis zu fünf
haben). Die bearbeiteten PNGs legt man in denselben Ordner wie die Sprites; `spritepatch` schreibt
dann zusätzlich `roomN.crm` für jeden geänderten Raum. Die Größe muss gleich bleiben, und eine
Raumdatei passt nur zu der Spielversion, aus der sie stammt.

### check – Übersetzung prüfen

```bash
AGSTranslate check <spiel> <übersetzung.trs|tra> [glossar.txt] [--spell de] [--languagetool url]
```

Prüft die Übersetzung gegen das Spiel und listet die Funde nach Art geordnet. Die Datei wird
nicht verändert.

- `--spell de` meldet unbekannte Wörter mit einem Hunspell-Wörterbuch (offline). Eigene Wörter
  (Namen, Orte) stehen in einer `words.txt` neben der Übersetzung, eine Zeile pro Wort.
- `--languagetool http://localhost:8081` prüft zusätzlich Grammatik mit einem LanguageTool-Server;
  `https://api.languagetool.org` ist der öffentliche (die Texte gehen dann ins Internet).

```
$ AGSTranslate check Unavowed/unavowed.ags arbeit/Deutsch.trs glossar.txt
== Too wide (1) ==
WARNING: Skip to Origin
    Button "Button1" (font 0, 81×18 px): text is 93 px wide, 12 px too wide (TrueType: estimated)

== Inconsistent (2) ==
INFO: &15 What do you want to know?
    translated in 3 ways: "Was wollen Sie wissen?" (1×), "Was wollen sie wissen?" (1×), "Was willst du wissen?" (1×)
...
0 errors, 1 warnings, 2 notes
```

Jeder Fund zeigt die Stufe (`ERROR`, `WARNING`, `INFO`), den Originaltext (wie in der TRS) und
eine Erklärung. Was die einzelnen Arten bedeuten, wie genau die Breitenmessung ist und wie ein
Glossar aussieht, steht in der [Anleitung, Kapitel 14](Anleitung.md#14-übersetzung-prüfen).

Rückgabewert: `2`, wenn mindestens ein **Fehler** (falsche Platzhalter) gefunden wurde, sonst `0`.
So kann ein Skript den TRA-Bau abbrechen:

```bash
AGSTranslate check spiel.ags Deutsch.trs glossar.txt > pruefung.txt && \
AGSTranslate trs2tra spiel.ags Deutsch.trs Deutsch.tra
```

### install / uninstall – in den Spielordner installieren

```bash
AGSTranslate install <spiel> <Deutsch.tra> [fonts...] [--force]
AGSTranslate uninstall <spiel>
```

`install` kopiert die TRA und die angegebenen Fonts in den Spielordner und setzt die Sprache in
der `acsetup.cfg` (im Spielordner und in der Benutzer-`acsetup.cfg` der Engine, falls vorhanden).
Fonts können Dateien (`agsfntN.ttf`/`.wfn`) oder Ordner sein; bei einem Ordner werden alle
`agsfnt*`-Dateien darin genommen, dazu ein Sprite-Patch (`acsprset.spr` + `sprindex.dat`) und
bearbeitete Räume (`roomN.crm`), falls dort welche liegen.

```
$ AGSTranslate install "Blackwell Legacy/Blackwell Legacy.ags" arbeit/Deutsch.tra arbeit/fonts
Installed "Deutsch" into /spiele/Blackwell Legacy
  added     Deutsch.tra
  added     agsfnt6.wfn
  replaced  agsfnt7.wfn (original backed up)
  language  set in /spiele/Blackwell Legacy/acsetup.cfg
Backup: /spiele/Blackwell Legacy/agstranslate-backup/20261026-053505
Undo with: AGSTranslate uninstall <game>
```

- Jede ersetzte Datei und jede geänderte `acsetup.cfg` wird vorher in
  `agstranslate-backup/<Datum-Uhrzeit>/` gesichert.
- Abbruch **ohne Änderung**, wenn die TRA für ein anderes Spiel bzw. eine andere Version erstellt
  wurde (mit `--force` trotzdem), ein Font falsch heißt, die Quelldateien schon im Spielordner liegen
  oder eine Zieldatei ein Link ist.

`uninstall` macht die **letzte** Installation rückgängig: gesicherte Dateien kommen zurück,
hinzugefügte Dateien werden nach `agstranslate-backup/<…>/removed/` verschoben (nicht gelöscht).
Mehrmals aufgerufen, geht es Installation für Installation zurück.

### pack – Spielerpaket erstellen

```bash
AGSTranslate pack <spiel> <Deutsch.tra> <aus.zip> [fonts...]
```

Erstellt eine Zip-Datei mit dem Ordner `Deutsch-Patch`: TRA, Fonts, `install.sh`/`uninstall.sh`
(Linux/macOS), `install.bat`/`uninstall.bat` (Windows) und `LIESMICH.txt`. Spieler entpacken den
Ordner in den Spielordner und starten das Installationsskript. Einzelheiten:
[Anleitung, Kapitel 15](Anleitung.md#spielerpaket-erstellen).

Der Name der TRA darf keine Leerzeichen oder Sonderzeichen enthalten (er wird in den Skripten
verwendet). Warnungen gibt es bei einer TRA für eine andere Spielversion, bei einer UTF-8-TRA für
ein 8-Bit-Spiel und wenn Fonts enthalten sind (Rechte!).

### translate – leere Einträge maschinell übersetzen

```bash
AGSTranslate translate <ein.trs|tra> <aus.trs> [--service google|deepl|claude|openai] [--from en] [--to de]
                       [--informal|--formal] [--glossary datei] [--model name] [--url api-adresse]
```

Übersetzt alle **leeren** Einträge mit dem gewählten Dienst und schreibt das Ergebnis als TRS.
Vorhandene Übersetzungen bleiben unverändert.

| Option | Standard | Bedeutung |
|---|---|---|
| `--service` | `google` | `google` (ohne Schlüssel, inoffiziell), `deepl`, `claude` oder `openai` (jeder OpenAI-kompatible Dienst, auch lokal) |
| `--from` / `--to` | `en` / `de` | Sprachcodes; `--from auto` lässt den Dienst die Sprache erkennen |
| `--informal` / `--formal` | – | Anrede *du* bzw. *Sie* (DeepL, Claude) |
| `--glossary` | – | Glossar-Datei ([Format](Anleitung.md#glossar)); nur Claude und `openai` nutzen sie |
| `--model` | `claude-opus-5-5` | anderes Claude-Modell; bei `openai` der Modellname (Pflicht, oder `OPENAI_MODEL`) |
| `--url` | `https://api.openai.com/v1` | nur `openai`: Basisadresse der API, z.B. `http://localhost:11434/v1` (Ollama) oder `OPENAI_BASE_URL` |

Die Schlüssel kommen aus den Umgebungsvariablen `DEEPL_AUTH_KEY`, `ANTHROPIC_API_KEY` und
`OPENAI_API_KEY`, nicht von der Kommandozeile, damit sie nicht in der Shell-History landen. Lokale
Server wie Ollama brauchen keinen Schlüssel:

```bash
AGSTranslate translate Deutsch.trs Deutsch-mt.trs --service openai --url http://localhost:11434/v1 --model llama3.3
```

```bash
export DEEPL_AUTH_KEY=xxxxxxxx:fx
AGSTranslate translate Deutsch.trs Deutsch-mt.trs --service deepl --informal
```

```
Translating 1532 empty entries with DeepL (en → de)
1532 entries translated → Deutsch-mt.trs
```

Voice-Präfixe, Leerzeichen am Rand, `[`-Umbrüche und Platzhalter bleiben erhalten (Einzelheiten in
[Kapitel 16 der Anleitung](Anleitung.md#16-maschinelle-übersetzung-deepl-claude-google)). Bricht
der Dienst mittendrin ab oder hältst du den Lauf mit Strg+C an, schreibt AGSTranslate die bis dahin
übersetzten Einträge trotzdem und endet mit Code 2. Bei langen Läufen wird die Ausgabedatei außerdem alle
250 Einträge zwischengespeichert. Übersieht ein Sprachmodell in einem Block eine Zeile, fragt AGSTranslate
den Block in Hälften erneut an. Liegt die Kontextdatei (`Name.context.json`, von `extract`) neben der
TRS, wird ein Satz, den dieselbe Figur
mehrmals sagt, überall gleich übersetzt (außer die Anrede du/Sie unterscheidet sich). Danach mit `check` prüfen.

### mcp – als MCP-Server für KI-Programme

```bash
AGSTranslate mcp
```

Startet einen [Model-Context-Protocol](https://modelcontextprotocol.io)-Server auf stdin/stdout.
KI-Programme wie Claude Code oder Claude Desktop können damit Spiele lesen und Übersetzungen
bearbeiten. Einrichtung und Werkzeuge: [MCP.md](MCP.md).

### Umwandlung aus CSV/TSV/PO (alte Form)

```bash
AGSTranslate <spiel> <ein.csv|ein.tsv|ein.po|ein.trs> <aus.tra> [--8bit|--utf8]
```

Erstellt eine TRA direkt aus einer Tabelle oder einer PO-Datei (z.B. aus einem Übersetzungsdienst):

- **CSV**: Spalte 1 Original, Spalte 2 Übersetzung, Trennzeichen `;`. Felder mit `;`,
  Anführungszeichen oder Zeilenumbrüchen in `"..."` (Anführungszeichen darin verdoppeln).
- **TSV**: wie CSV, Trennzeichen Tabulator.
- **PO**: `msgid` = Original, `msgstr` = Übersetzung.
- CSV/TSV/PO als UTF-8 speichern. Die TRA wird 8-Bit (bei UTF-8-Spielen UTF-8); `--utf8` erzwingt UTF-8.

## 4. Kodierung: --8bit und --utf8

`--8bit` und `--utf8` können an beliebiger Stelle stehen und gelten für `extract`, `merge`,
`tra2trs`, `trs2tra` und die Umwandlungsform. Sie legen die Kodierung der geschriebenen TRS/TRA
fest (`//#Encoding=ASCII` bzw. `//#Encoding=UTF-8`); die Texte werden dabei korrekt umgerechnet.
Ohne Option gilt die Kodierung der Eingabe bzw. des Spiels.

### Welche Kodierung?

`info` zeigt unter `Encoding`, wie das Spiel seine Texte speichert:

| Spiel | Übersetzung enthält | Kodierung |
|---|---|---|
| `UTF-8` | beliebige Zeichen | UTF-8 |
| `8-bit, codepage 1252` | nur Zeichen der Codepage (Deutsch, Französisch, Spanisch, Italienisch …) | **8-Bit** – läuft mit jeder Engine unter Windows, Linux und macOS |
| `8-bit, codepage 1252` | Zeichen außerhalb der Codepage (Polnisch, Russisch …) | UTF-8 – nur AGS 3.6+ und **nur unter Windows** |

**Warum nicht immer UTF-8?** Speichert das Spiel seine Texte 8-bittig, rechnet die Engine bei einer
UTF-8-TRA alle Originaltexte mit einer Windows-Funktion um (`setlocale(LC_CTYPE, ".1252")` in
`Engine/ac/translation.cpp`). Unter Linux und macOS gibt es diese Locale nicht: jeder Schlüssel wird
leer, und das Spiel bleibt komplett in der Originalsprache – ohne Fehlermeldung. Aufgefallen mit
Blackwell Legacy unter Linux: dieselbe Übersetzung als 8-Bit-TRA funktioniert. Das Tool warnt:

```
Warning: The game stores its texts as 8-bit, so for a UTF-8 translation the engine converts the keys with a
Windows locale (".1252"). The Linux and macOS engine cannot do that and shows the original texts. All characters
of this translation exist in codepage 1252: an 8-bit translation works everywhere.
```

**„ “ – … in einer 8-Bit-TRA:** Diese Zeichen gibt es in Codepage 1252 (Bytes 0x84, 0x93, 0x96,
0x85), aber die Engine sucht sie im Font unter genau diesen Codes – dort haben TrueType-Fonts kein
Zeichen. Entweder `"` und `-` verwenden oder die Zeichen im Font-Editor an diesen Codes anlegen
(*Go to* `0x84` → *Copy from* bzw. Zeichnen).

**Engines vor 3.6** kennen kein UTF-8:

```
Warning: UTF-8 translations need AGS 3.6 or later, but the game uses AGS 3.5.1.14; it will show garbled special characters. Use an 8-bit translation.
```

**Eine TRS umstellen:** nicht einfach die Kopfzeile ändern (die Datei bliebe in der alten Kodierung
gespeichert), sondern umschreiben lassen:

```bash
AGSTranslate merge <spiel> alt.trs neu.trs --8bit     # oder --utf8
```

## 5. Warnungen verstehen

Warnungen stehen auf stderr und beginnen mit `Warning:`. Das Ergebnis wird trotzdem geschrieben.

**Font-Warnungen** (bei `trs2tra` und der Umwandlungsform):

```
Warning: Font 8 (agsfnt8.ttf, IsWasted): no glyph for ß (179×), “ (30×), „ (30×)
Warning: Font 5 (agsfnt5.ttf, BBSesque): ä ö ü Ä Ö Ü look identical to a o u A O U (accents or umlaut dots missing in the font)
Warning: Not every font is used for translated text; fonts that only show e.g. symbols or titles can be ignored.
```

- *no glyph for* – das Zeichen fehlt in diesem Font; die Zahl sagt, wie oft es in der Übersetzung
  vorkommt. Wird der Font für übersetzten Text benutzt, bleibt die Stelle im Spiel leer.
- *look identical to* – das Zeichen ist im Font nur eine Kopie des Grundbuchstabens (Umlaut ohne
  Punkte).
- Bei 8-Bit-TRAs steht zusätzlich der Code dabei (`„ (code 132, 30×)`): unter diesem Code muss der
  Font das Zeichen haben.
- Fonts ohne den passenden Grundbuchstaben (z.B. reine Großbuchstaben-Fonts) werden nicht gemeldet.
- Abhilfe: Zeichen mit dem Font-Editor ergänzen oder das Zeichen in der Übersetzung vermeiden.

**Weitere Warnungen**

| Warnung | Bedeutung |
|---|---|
| `N text(s) contain characters that do not exist in codepage 1252 and were stored as '?' ...` | Die 8-Bit-TRA/TRS kann Zeichen nicht speichern (z.B. polnische Buchstaben in 1252); sie wurden zu `?` → `--utf8` |
| `... converts the keys with a Windows locale ...` | UTF-8-TRA für ein 8-Bit-Spiel: läuft nur unter Windows → `--8bit`, wenn alle Zeichen in die Codepage passen ([Kapitel 4](#4-kodierung---8bit-und---utf8)) |
| `UTF-8 translations need AGS 3.6 or later ...` | Spiel zu alt für UTF-8 → `--8bit` |
| `The file uses backslashes as plain characters ...` | Alte TRS (vor AGS 3.5.1), in der `\` ein normales Zeichen ist; wird richtig gelesen, beim Speichern als `\\` geschrieben |
| `N translation(s) contain garbled characters ...` | Zeichensalat wie `ï¿½` oder `Ã¼` aus einer falschen Umwandlung → in der TRS korrigieren |
| `The game fonts could not be checked: ...` | Fonts nicht lesbar; die TRA wurde trotzdem erstellt |

## 6. Rückgabewerte und Fehlermeldungen

| Code | Bedeutung |
|---|---|
| `0` | Erfolg (auch mit Warnungen; bei `check`: keine Fehler gefunden) |
| `1` | Falsche Benutzung – die Hilfe wurde angezeigt |
| `2` | Fehler: Datei fehlt, kein AGS-Spiel, beschädigte Datei, Schreibfehler; bei `check`: Platzhalterfehler in der Übersetzung |

Beispiele:

```
$ AGSTranslate info /falsch/spiel.exe
Error: Game file not found.                        (Code 2)
$ AGSTranslate info README.md
Error: No AGS game data found in 'README.md'.      (Code 2)
```

TRS-, TRA- und exportierte Font-Dateien werden **atomar** geschrieben: bei einem Fehler bleibt eine vorhandene Zieldatei unverändert.

## 7. Das TRS-Format

Eine TRS ist eine Textdatei mit einem Kopf und danach Paaren aus Original- und Übersetzungszeile:

```
// AGS TRANSLATION SOURCE FILE
// ...
//#GameID=156899796
//#GameName=Unavowed
//#NormalFont=DEFAULT
//#SpeechFont=DEFAULT
//#TextDirection=DEFAULT
//#Encoding=UTF-8
//#Language=
//#AutoTranslateParserSaid=OFF
// ...
&179 Are you demon, man or woman?
&179 Bist du ein Dämon, Mann oder Frau?
Where am I?
Wo bin ich?
Open the door
                                        ← leer = nicht übersetzt
```

Regeln:

- Die Zeile nach einer Originalzeile ist **immer** deren Übersetzung – auch wenn sie leer ist oder
  mit `//` beginnt. Keine Zeilen einfügen oder löschen, sonst verschiebt sich alles.
- **Originalzeilen nie ändern**, auch keine Leerzeichen am Ende.
- `&N ` am Anfang = Sprachausgabe Nummer N. In der Übersetzung beibehalten.
- `[` = Zeilenumbruch im Spiel, `%s`/`%d` = Platzhalter: an passender Stelle beibehalten.

Kopfoptionen:

| Option | Werte | Wirkung |
|---|---|---|
| `GameID`, `GameName` | vom Tool gesetzt | Spielerkennung; `trs2tra` übernimmt sie aus dem Spiel |
| `NormalFont`, `SpeechFont` | `DEFAULT` oder Font-Nummer | Andere Fonts für diese Sprache verwenden (z.B. einen Font mit Umlauten) |
| `TextDirection` | `DEFAULT`, `LEFT`, `RIGHT` | Schreibrichtung (RIGHT für Hebräisch/Arabisch) |
| `Encoding` | `ASCII` (8-Bit) oder `UTF-8` | Kodierung von TRS und TRA |
| `Language` | z.B. `de`, `de_DE` | Sprachkennung für Skripte |
| `AutoTranslateParserSaid` | `ON`/`OFF` | Nur für Text-Parser-Spiele |

`NormalFont`/`SpeechFont` sind ein Ausweg, wenn ein Font keine Umlaute hat, aber ein anderer
Font des Spiels in passender Größe schon (Nummern siehe `fonts`).

## 8. Typische Abläufe

### Neue Übersetzung

```bash
AGSTranslate info  Spiel/Spiel.exe                          # Version und Textkodierung prüfen
AGSTranslate extract Spiel/Spiel.exe arbeit/Deutsch.trs     # TRS in der Kodierung des Spiels
# ... arbeit/Deutsch.trs übersetzen (Translator-GUI oder Texteditor) ...
AGSTranslate trs2tra Spiel/Spiel.exe arbeit/Deutsch.trs arbeit/Deutsch.tra
cp arbeit/Deutsch.tra Spiel/                                # Sprache im Spiel wählen
```

### Nach einem Spiel-Update

```bash
cp arbeit/Deutsch.trs arbeit/Deutsch.vor-update.trs          # Sicherung
AGSTranslate merge Spiel/Spiel.exe arbeit/Deutsch.vor-update.trs arbeit/Deutsch.trs
# neue Zeilen ("untranslated") übersetzen, "obsolete" am Dateiende prüfen
AGSTranslate trs2tra Spiel/Spiel.exe arbeit/Deutsch.trs arbeit/Deutsch.tra
```

### Nur eine alte TRA vorhanden

```bash
AGSTranslate merge Spiel/Spiel.exe Spiel/Deutsch.tra arbeit/Deutsch.trs
```

Ergebnis: vollständige TRS mit allen Texten des Spiels, die alten Übersetzungen eingetragen.

### Fonts prüfen

```bash
AGSTranslate fonts Spiel/Spiel.exe                      # welche Fonts, woher, welche Größe
AGSTranslate trs2tra Spiel/Spiel.exe arbeit/Deutsch.trs /tmp/test.tra   # Font-Warnungen lesen
AGSTranslate fonts Spiel/Spiel.exe arbeit/fonts         # Sicherung/Export zum Bearbeiten
```

## 9. Skripte

### Bash: TRA bauen, nur bei Erfolg ins Spiel kopieren

```bash
#!/usr/bin/env bash
set -euo pipefail
GAME="$HOME/Spiele/Unavowed/Unavowed.exe"
TRS="arbeit/Deutsch.trs"
OUT="arbeit/Deutsch.tra"

AGSTranslate trs2tra "$GAME" "$TRS" "$OUT" 2> arbeit/warnungen.txt
cat arbeit/warnungen.txt
cp "$OUT" "$(dirname "$GAME")/"
echo "Installiert. Warnungen: $(grep -c '^Warning:' arbeit/warnungen.txt || true)"
```

`set -e` bricht beim Rückgabewert 2 ab, bevor kopiert wird.

### PowerShell (Windows)

```powershell
$game = "C:\Spiele\Unavowed\Unavowed.exe"
.\AGSTranslate.exe trs2tra $game arbeit\Deutsch.trs arbeit\Deutsch.tra 2> arbeit\warnungen.txt
if ($LASTEXITCODE -ne 0) { Get-Content arbeit\warnungen.txt; exit $LASTEXITCODE }
Copy-Item arbeit\Deutsch.tra (Split-Path $game)
```

### Mehrere Sprachen auf einmal

```bash
for lang in Deutsch Francais Espanol; do
  AGSTranslate trs2tra "$GAME" "arbeit/$lang.trs" "arbeit/$lang.tra" || exit 1
done
```

## 10. Häufige Fragen

**Das Spiel zeigt die Übersetzung nicht an.**
TRA nicht im Spielordner, Sprache nicht ausgewählt, oder die TRA wurde für eine andere
Spielversion erstellt (Spiel-ID). Mit `info` die ID prüfen und die TRA mit der aktuellen Spieldatei
neu erstellen.

**Einzelne Zeilen bleiben englisch.**
Noch nicht übersetzt, oder das Original hat sich geändert → `merge`.

**Umlaute fehlen.**
Font-Warnungen von `trs2tra` lesen; das ist fast immer ein Font-Problem (siehe Font-Editor).

**Unter Linux/macOS bleibt alles englisch, unter Windows geht es.**
UTF-8-TRA für ein Spiel mit 8-Bit-Texten → mit `--8bit` neu erstellen ([Kapitel 4](#4-kodierung---8bit-und---utf8)).

**„ “ – … fehlen, Umlaute gehen.**
8-Bit-TRA: der Font braucht die Zeichen an den Codes 0x84/0x93/0x96/0x85 (Font-Editor), oder `"`
und `-` verwenden. Eine UTF-8-TRA löst es auch, läuft bei 8-Bit-Spielen aber nur unter Windows.

**Meine alte Übersetzung hat `$`, `=` oder `\` statt Umlauten.**
Das war früher der übliche Trick: ein selbst gebauter Font zeichnet an diesen Stellen Umlaute.
Besser: die Ersatzzeichen in echte Umlaute umwandeln und die Umlaut-Zeichen im Font an ihre echten
Codes (ä = 0xE4 usw.) kopieren – dann funktionieren auch Fonts und Texte, die später dazukommen.

**Kann ich die TRS mit einem normalen Texteditor bearbeiten?**
Ja. Beim Speichern die Kodierung beibehalten (UTF-8 bei `//#Encoding=UTF-8`) und keine Zeilen
einfügen oder löschen.

**Funktioniert das mit anderen Spielen?**
Ja, mit jedem AGS-Spiel; am besten mit AGS 3.x. Siehe [Anleitung, Kapitel 8](Anleitung.md#8-andere-spiele).
