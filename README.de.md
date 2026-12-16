# KnobFlyout

**Lautstärke pro App für Windows mit einem echten Lautstärke-Drehknopf** – mit Profilen, Bildschirmanzeige (OSD) und Media-Flyout.

Am Knopf drehen, und KnobFlyout ändert die Lautstärke genau der Apps, die du willst (zum Beispiel nur das Spiel, nur Discord oder nur Spotify), statt die des ganzen Systems. Ein kleines OSD zeigt, was passiert ist, ein Media-Flyout zeigt, was gerade läuft.

🇬🇧 [English version](README.md)

---

## Inhalt

- [Funktionen](#funktionen)
- [Voraussetzungen](#voraussetzungen)
- [Installation](#installation)
- [Tutorial](#tutorial)
- [Bedienung](#bedienung)
- [Profile](#profile)
- [OSD (Lautstärke-Anzeige)](#osd-lautstärke-anzeige)
- [Media-Flyout](#media-flyout)
- [Position](#position)
- [Designs](#designs)
- [Spotify (optional)](#spotify-optional)
- [YouTube in Firefox und Chrome (optional)](#youtube-in-firefox-und-chrome-optional)
- [Einstellungen im Überblick](#einstellungen-im-überblick)
- [Dateien](#dateien)
- [Aus dem Quellcode bauen](#aus-dem-quellcode-bauen)
- [Danksagung](#danksagung)

---

## Funktionen

- **Lautstärke pro App statt Systemlautstärke** – der Drehknopf (oder die Tasten Lauter / Leiser / Stumm) steuert nur die Apps des aktiven Profils.
- **Profile** – bis zu 6 (Standard: Gaming, Komm., Musik, Video), jeweils mit Name, Logo und Farbe. Wechsel mit einer Taste.
- **Neue-App-Erkennung** – spielt eine unbekannte App Ton ab, fragt ein Popup, zu welchem Profil sie gehört. Lässt sich abschalten.
- **Automatisch einsortieren** (standardmäßig an) – Spiele, Browser, Musik- und Chat-Apps landen von selbst im passenden Profil; Unbekanntes fragt weiter das Popup.
- **OSD** – zeigt Lautstärke und Stumm je App, Profilwechsel, Feststell-/Num-/Rollen-Taste und Positionswechsel.
- **Media-Flyout** – Titel, Interpret, Cover, Fortschrittsleiste (klicken oder ziehen zum Springen), Zurück / Play-Pause / Weiter, Skip ± (10 s, einstellbar), „…“-Menü und Quellen, wenn mehrere Apps gleichzeitig spielen. Bleibt auf Wunsch stehen bei Programmen deiner Wahl, z. B. solange Spotify spielt.
- **9 OSD-Designs und 9 Media-Flyout-Designs** – vom ModernFlyouts- und Windows-11-Look über Dynamic Island, macOS, Material You, Gaming-HUD, Hardware-Regler und Drehknopf bis zu frei einstellbaren Designs. Jedes Flyout-Design lässt sich anpassen und unter eigenem Namen speichern.
- **Freie Platzierung** – 9 Plätze je Bildschirm, mehrere Bildschirme, Verschieben mit der Maus, gespeicherte Positionen, per Hotkey durchschaltbar.
- **Spotify Web API** (optional) – steuert Spotifys eigene Lautstärke.
- **Maus-Modus** (optional) – das Mausrad über einem Fenster mit Ton regelt die Lautstärke dieser App.
- **YouTube in Firefox und Chrome** (optional) – mit einer kleinen Browser-Erweiterung ändert der Knopf die Lautstärke im YouTube-Player selbst statt die des ganzen Browsers.
- **Deutsch und Englisch**, Theme hell, dunkel oder wie das System.
- **Autostart** – mit Windows starten, umschaltbar in den Einstellungen und im Task-Manager („Autostart-Apps“).
- Läuft im Infobereich der Taskleiste, **keine Administratorrechte** nötig.

## Voraussetzungen

- Windows 10 (Version 2004 / Build 19041 oder neuer) oder Windows 11, 64 Bit
- Ein Drehknopf oder eine Tastatur, die die normalen Medientasten **Lauter / Leiser / Stumm** sendet (das tun die meisten Multimedia-Tastaturen, Lautstärke-Knöpfe und Makro-Pads)

Das Setup bringt alles mit, eine eigene .NET-Installation ist nicht nötig.

## Installation

1. **`KnobFlyout-Setup.exe`** unter [Releases](../../releases) herunterladen und starten.
2. Sprache wählen (Deutsch / English).
3. Zielordner wählen – Standard `%LocalAppData%\Programs`. Der Ordner **`KnobFlyout`** wird dort automatisch angelegt.
4. Zusätzliche Aufgaben wählen: Desktop-Verknüpfung, Startmenü-Eintrag (damit die Windows-Suche KnobFlyout findet), mit Windows starten.
5. **Installieren**, dann **Fertigstellen** – KnobFlyout startet und erscheint im Infobereich der Taskleiste (neben der Uhr).

Hinweise:

- **Windows SmartScreen** warnt eventuell, weil das Setup nicht signiert ist: „Weitere Informationen“ → „Trotzdem ausführen“.
- Für geschützte Ordner wie `C:\Program Files` bietet das Setup an, sich als Administrator neu zu starten.
- **Autostart** lässt sich später in den Einstellungen (Seite **Allgemein**) oder im Task-Manager unter „Autostart-Apps“ ein- und ausschalten – KnobFlyout steht dort immer in der Liste.
- **Update:** einfach das neuere Setup ausführen – es erkennt die installierte Version, ein Klick auf **Aktualisieren** genügt. Ordner, Einstellungen, Spotify-Anmeldung, Autostart und Verknüpfungen bleiben, wie sie sind; KnobFlyout wird dafür kurz beendet und lässt sich am Ende wieder starten. „Ordner oder Optionen ändern …“ gibt es weiterhin, falls du etwas anderes willst.
- **Umstieg von ModernFlyout** (dem alten Namen): Das Setup übernimmt Einstellungen und Spotify-Verbindung und entfernt die alte Version.
- **Deinstallieren:** Windows-Einstellungen → Apps → Installierte Apps → KnobFlyout → Deinstallieren. Dabei wird der Programmordner samt Einstellungen gelöscht.

## Tutorial

Beim ersten Start öffnet sich ein kurzes Tutorial (das Neue-App-Popup wartet, bis es zu ist). Es erklärt Knopf, Profile und Funktionen und richtet sie direkt mit dir ein. Die Vorschauen sind live: Sie reagieren auf deinen Knopf (oder die Knöpfe − und + darunter) und zeigen, was wirklich läuft, und ihre Knöpfe wirken wirklich. Was du dort änderst, gilt sofort.

Auf der ersten Seite wählst du **Interaktiv** (Schritt für Schritt) oder **Video**: eine Minute Animation mit den echten OSD-Karten und Flyouts in deinem Design (Drehen und drücken, Profile, Media-Flyout, Look, Position). Leertaste oder Klick ins Bild pausiert, ← / → springen 5 Sekunden, die Zeitleiste ist in Kapitel geteilt und lässt sich anklicken oder ziehen, Esc kehrt zur ersten Seite zurück. Am Ende (oder mit **Überspringen**) geht es zu „Alles bereit“.

Im Schritt „Von Hand einsortieren“ probierst du das Popup aus; daneben steht, welches Logo zu welchem Profil gehört. Weiter geht es auch ohne Klick.

Die Schritte: Drehen und drücken · Profil-Hotkey · Profile · eigene Profile (auch die vorgefertigten lassen sich ändern und löschen) · automatisch einsortieren · von Hand einsortieren · Media-Flyout · Look (direkt im Tutorial anpassbar: Vorlage, Aufbau, Farben, Deckkraft) · Platz auf dem Bildschirm. Snap-Punkte stehen unter „Alle Funktionen“.

Am Schluss wählst du: **Zum Programm**, **Tour durch die Einstellungen** oder **Alle Funktionen anzeigen**. Die Tour (auch unter **Einstellungen → Allgemein → Tour durch die Einstellungen**) führt durch das echte Einstellungsfenster, bis zu Spotify und YouTube: Sie hebt Schritt für Schritt eine Einstellung hervor und erklärt sie in einer Sprechblase (Zurück, Weiter; ✕, Esc oder ein Klick neben Sprechblase und erklärte Einstellung beendet sie). Alle Funktionen ist eine Übersicht über alles, was KnobFlyout kann; jede Funktion lässt sich dort gleich ausprobieren und einstellen.

Du kannst es jederzeit überspringen. Es kommt wieder, wenn du die Einstellungen öffnest, bis du **Nicht mehr anzeigen** anhakst. Später findest du es unter **Einstellungen → Allgemein → Tutorial**.

## Bedienung

### Tasten

| Aktion | Standard-Taste | Was passiert |
|---|---|---|
| Knopf nach rechts / links drehen | Lauter / Leiser | Ändert die Lautstärke der Apps im aktiven Profil (2 % pro Klick) |
| Stumm-Taste drücken | Stumm | Schaltet diese Apps stumm / wieder laut |
| Lauter / Leiser / Stumm auf eigenen Hotkeys | nicht festgelegt | Wirkt genau wie der Knopf (Halten wiederholt); einstellbar unter **Lautstärke** oder **Hotkeys**. Regelt beim Profil Windows die Lautstärke, bekommt Windows die echte Lautstärke-Taste |
| Profil wechseln | **Strg + Umschalt + P** (kurz) | Nächstes Profil, Anzeige im OSD |
| Nächste App wählen | nicht festgelegt | Nur bei **Nur eine App steuern**: die nächste der gerade spielenden Apps des Profils wird gewählt, das OSD zeigt sie |
| Maus-Modus an / aus | nicht festgelegt | Schaltet den Maus-Modus ein oder aus (Seite **Lautstärke** oder **Hotkeys**); das OSD zeigt den neuen Zustand |
| Nächste gespeicherte Position | Strg + Umschalt + P **halten** (600 ms) | Setzt OSD und Flyout auf die nächste gespeicherte Position (braucht gespeicherte Positionen); weiter halten = weiter durchschalten |
| Skip vor / zurück | nicht festgelegt | Springt im laufenden Titel um die **Skip-Weite** (5–60 s, Standard 10 s; gilt auch für die ±-Knöpfe im Flyout). Die Hotkeys nehmen die Quelle, die gerade spielt, auch wenn das Flyout eine andere zeigt (danach zeigt es diese); die gezeigte Quelle bleibt Ziel, solange sie spielt und bis 10 s nach ihrer Pause bzw. dem letzten Sprung dort. Die ±-Knöpfe im Flyout springen immer in der gezeigten Quelle. Wirkt, solange etwas spielt, und bis 10 s nach der Pause (jeder Sprung zählt neu). Sonst geht die Taste an die App im Vordergrund, z. B. ein Spiel. **Skip nur bei Wiedergabe** aus (Media-Flyout oder „…“-Menü): Die Tasten skippen immer. Videos im Browser skippen über die Browser-Erweiterung, wenn sie verbunden ist (auch wenn der Browser Windows keine Zeitleiste meldet), sonst über Windows. **Skip-Hotkey halten** (Media-Flyout bzw. Hotkeys): „Einmal skippen“ (Standard), „Weiter skippen“ (solange gehalten, springt es immer wieder) oder „Vorspulen“ (Skip vor gehalten: das Video läuft mit 2×, 4× oder 8×, bis du loslässt, getippt: ein Sprung; geht im Browser über die Erweiterung ab 1.3, Skip zurück und alles andere skippt weiter). Im Livestream springen die Skip-Hotkeys ebenfalls um die Skip-Weite (innerhalb des Bereichs, den man zurückspulen kann). **Livestream halten: zu Live, sonst vorspulen** (direkt darunter, Standard an): Skip vor gehalten springt bei einem Livestream, der hinter Live liegt, zu Live wie der LIVE-Knopf; ist er schon auf Live, spult er im eingestellten Tempo vor, bis du loslässt, und geht von selbst auf normales Tempo, wenn der Puffer aufgebraucht ist; in jedem Modus (Browser-Erweiterung ab 1.3.5) **Apps ohne Skip** (Media-Flyout oder Hotkeys → Skip): Ist das Ziel der Skip-Hotkeys eine dieser Apps (z. B. Spotify gewählt), springen sie dort nicht, sondern **lassen die Taste durch** (an Windows bzw. das Programm im Vordergrund) oder **wechseln den Titel** (nächster / voriger). Die ±-Knöpfe im Flyout springen weiter. |
| Play/Pause | Play/Pause | Wie Windows: die Quelle, die Windows als aktuell meldet. **Play/Pause-Taste steuert das Flyout** (Media-Flyout → Tasten bzw. Hotkeys, Standard aus): immer die Quelle, die das Flyout gerade zeigt, auch ein Video-Tab |
| Nächster Titel (Geste) | aus | z. B. Play/Pause zweimal schnell drücken |
| Quelle wechseln (Geste) | aus | z. B. Play/Pause lange halten. **Beim Wechseln:** „Umschalten“ (alte Quelle pausieren, neue starten, Standard) oder „Nur wählen“ (nichts wird pausiert oder gestartet; die Play/Pause-Taste steuert danach die gewählte Quelle, Halten zum Wechseln löst kein Play/Pause aus). Gilt auch für „Nächste Quelle“ im „…“-Menü |
| Zuweisen-Hotkey je Profil | nicht festgelegt | Nur solange das Neue-App-Popup offen ist: weist die App diesem Profil zu |
| Feststell- / Num- / Rollen-Taste | – | Zeigt An / Aus im OSD |
| Eigene Hotkeys | keine | Seite **Hotkeys** → **Eigene Hotkeys** → „+ Hotkey hinzufügen“. Je Hotkey: **Taste** (jede Taste oder Kombination, auch Strg, Umschalt, Alt oder Win allein, Medientasten und der Knopf: drücken, rechts, links), **Wie oft drücken** (1×–5×, z. B. viermal Strg), **Höchstens so lange zwischen den Drücken** (150–1500 ms), **Beim letzten Druck halten** mit **Haltedauer** (200–3000 ms; so geht auch einfach „lange halten“ oder „zweimal tippen und halten“), **Taste wirkt weiter normal** (an = die Taste tut zusätzlich, was sie sonst tut; aus = KnobFlyout fängt sie ab) und **Aktion**: Media-Flyout ein-/ausblenden oder anzeigen, Flyout angeheftet lassen, spielende App dauerhaft anzeigen (an/aus), Play/Pause der Quelle im Flyout, nächster/vorheriger Titel, Skip vor/zurück, nächste Quelle, Zufall, Wiederholen, nächste/gespeicherte Position, Position zurücksetzen, Einstellungen öffnen. Mehrere Hotkeys auf derselben Taste gehen auch (z. B. 1× = nächster Titel, 2× = vorheriger): Dann wartet ein einzelner Druck den Abstand ab. Eine andere Taste dazwischen bricht ab (Strg+C zählt nicht als Strg). Ist die Taste schon ein anderer KnobFlyout-Hotkey (z. B. der Profil-Hotkey), weist die Karte darauf hin: Wirkt sie weiter normal, löst jeder Druck auch diesen aus. Schalter im Kopf schaltet einen Hotkey aus, ohne ihn zu löschen. **Feedback beim Auslösen** (oben im Abschnitt, gilt für alle): **Leuchtrand** – ein Lichtstreifen läuft wie bei Gemini um das Media-Flyout, um eine kurze OSD-Karte mit der Aktion (z. B. „Anheften · An“) oder um beide (Aus = kein Rand); ist das Flyout danach nicht sichtbar (z. B. gerade ausgeblendet), läuft er an der OSD-Karte. **Farben** Gemini, Lila, RGB, Cover-Farbe (Farbe des Covers, ohne Cover die des Designs) oder eine eigene, **Dauer** 600–3000 ms, **Ton** (kein Ton, die Windows-Töne oder eine eigene Datei, ▶ zum Anhören). **Bei „Aus“** – wenn der Hotkey etwas ausschaltet (Anheften, Dauerhaft anzeigen, Flyout ausblenden, Zufall, Wiederholen): **Andersherum laufen** (Standard an; der Streifen startet immer oben in der Mitte und läuft bei An nach rechts, bei Aus nach links), eigene **Farben** (wie bei An, Rot, Grau, Gemini, Lila, RGB, Cover-Farbe, eigene) und eigener **Ton** (wie bei An, keiner, Windows-Ton, eigene Datei). **Testen: An** / **Testen: Aus** zeigen beides. Schaltet ein Hotkey „Dauerhaft anzeigen“ oder „Anheften“ aus, blendet das Flyout danach aus (läuft der Rand daran, wenn er durch ist), statt noch die ganze Anzeigedauer stehen zu bleiben; ebenso beim Ausschalten im „…“-Menü. Je Hotkey unter **Feedback**: „Wie eingestellt“, „Eigenes“ (eigener Rand, eigene Farben, eigener Ton) oder „Aus“ |

Alle Tasten lassen sich in den Einstellungen ändern (Seite **Hotkeys**): ins Feld klicken, neue Tastenkombination drücken, Esc bricht ab. Gesten können eine eigene Taste oder die Play/Pause-Taste nutzen; mit der Play/Pause-Taste funktioniert normales Play/Pause weiterhin.

Gut zu wissen:

- Solange KnobFlyout läuft, ändern die Lautstärke-Tasten **nicht mehr die Windows-Gesamtlautstärke** – sie steuern nur die Apps des aktiven Profils.
- Bei „Nur Apps mit Ton“ (Standard) wirkt der Knopf nur auf Apps des Profils, die gerade Ton abspielen. Spielt keine, ändert sich nichts.
- Windows gibt keine Tasten an normale Programme weiter, solange ein als Administrator laufendes Fenster im Vordergrund ist. Der Knopf reagiert dann so lange nicht.
- Der Knopf erreicht Apps auf **allen aktiven Ausgabegeräten**, nicht nur auf dem Windows-Standardgerät (z. B. ein Spiel, das auf dem Headset spielt, während die Lautsprecher Standard sind).

### Maus

| Wo | Aktion |
|---|---|
| Symbol in der Taskleiste | Linksklick → **Einstellungen**. Rechtsklick → Menü im Look des „…“-Menüs: **Einstellungen** · **Hotkeys aktiv** (Hauptschalter für alle KnobFlyout-Hotkeys; das Untermenü **Einzelne Hotkeys** schaltet Profil-, Skip-, Lautstärke-, Gesten-, Ziel-App- und eigene Hotkeys einzeln, das Menü bleibt offen) · **Modus** Voll / Lite · Maus-Modus · Nur eine App steuern · Automatisch wechseln · Browser-Erweiterung · OSD anzeigen · **Beenden**. Welche Einträge erscheinen: **Allgemein** → Verhalten → **Einträge im Tray-Menü** |
| KnobFlyout.exe starten | Öffnet die Einstellungen, auch wenn KnobFlyout schon läuft (mit Windows gestartet bleibt es im Hintergrund) |
| OSD / Media-Flyout | Ziehen zum Verschieben (Option „Mit der Maus verschieben“); rastet an gespeicherten Positionen ein; verschwindet es beim Ziehen, lässt es die Maus los |
| OSD / Media-Flyout | Klicken zum Ausblenden (Option „Per Klick ausblenden“) |
| Media-Flyout | **Anzeige:** an / aus, Anzeigedauer, dauerhaft anzeigen, „…“-Menü, Quellen · **Aussehen:** Design (anpassbar, mit Farben, Deckkraft, Vorlagen, Cover-Hintergrund und eigenen gespeicherten Designs) · **Skip:** Skip-Hotkeys, Weite, Halten · **Mediengesten:** Play/Pause-Taste steuert das Flyout, nächster Titel, Quelle wechseln |
| Fortschrittsleiste | Klicken oder ziehen zum Springen |
| Mausrad über einem Fenster (Maus-Modus) | Regelt statt zu scrollen die Lautstärke der App, zu der das Fenster gehört, mit deren Schrittweite, Anzeige im OSD. Über Fenstern ohne Ton scrollt das Rad normal. Einschalten auf der Seite **Lautstärke**, per eigenem Hotkey oder im Tray-Menü |
| „…“-Knopf | Menü mit Zufallswiedergabe, Wiederholen und mehr (siehe unten) |
| Quellen | Klick auf eine Quelle schaltet um (die bisherige pausiert); der kleine Pause-Punkt pausiert eine Quelle, ohne umzuschalten (Leiste und Punkt lassen sich abschalten) |
| Neue-App-Popup | Profil-Knopf = zuweisen, ⊘ = App ausschließen |

## Profile

Ein Profil ist eine Gruppe von Apps, die der Knopf gemeinsam steuert – zum Beispiel *Gaming* (Spiel), *Komm.* (Discord, Teams), *Musik* (Spotify), *Video* (Browser, VLC).

- **Apps zuweisen:** Seite **Profile & Apps** → App-Liste: In jeder Zeile gibt es einen Knopf je Profil und ⊘ zum Ausschließen. Oder direkt im Neue-App-Popup.
- **Schrittweite je App** (App-Liste, Auswahl am Ende jeder Zeile): 1, 2, 3, 4, 5 oder 10 % je Klick für diese App; „Schritt: Standard“ nimmt die normale Schrittweite (Spotify: die Spotify-Schrittweite). Regelt der Knopf mehrere Apps, bewegt sich jede um ihren eigenen Schritt.
- **Automatisch einsortieren** (Seite **Profile & Apps** oder im Tutorial): Neue Spiele (Steam, Epic, GOG, Xbox, die Spieleliste von Windows), Browser und Video-Player, Musik- und Chat-Apps landen ohne Nachfrage in dem Profil, das du für diese Art von App gewählt hast. Was KnobFlyout nicht erkennt oder auf „Nachfragen“ steht, geht wie gewohnt ins Popup. Bereits zugewiesene Apps bleiben, wo sie sind.
- **Neue-App-Popup:** erscheint, wenn eine noch nicht zugewiesene App Ton abspielt. Profil-Knopf klicken oder dessen Zuweisen-Hotkey drücken; ⊘ schließt die App aus. Ohne Klick verschwindet es nach 12 Sekunden, die App wird später erneut vorgeschlagen. Abschalten: Seite **Allgemein** oder **Profile & Apps** → **Zuweisungs-OSD anzeigen**. Automatisch einsortieren läuft dann weiter, alle anderen neuen Apps bleiben ohne Profil, bis du sie in der App-Liste zuweist.
- **Profile bearbeiten** (Seite **Profile & Apps**): bis zu 6 Profile; Name, Logo (44 Windows-Symbole oder ein eigenes Bild), Farbe, löschen, hinzufügen. Die Reihenfolge ist die Wechsel-Reihenfolge. Mindestens ein Profil bleibt. Je Profil wählbar, was der Knopf regelt: **die Apps im Profil**, **die Windows-Lautstärke mit KnobFlyout-OSD** (KnobFlyout regelt die Gesamtlautstärke) oder **die Windows-Lautstärke mit Windows-OSD** (die Lautstärke-Tasten gehen an Windows durch). Auch beim Anlegen im Tutorial.
- **Lite-Modus** (Allgemein → Modus, oder auf der ersten Seite des Tutorials): Der Knopf regelt nur die Windows-Lautstärke, dazu das Media-Flyout; keine Profile. **OSD anzeigen** (Allgemein) schaltet das KnobFlyout-OSD ab, dann erscheint beim Drehen die normale Windows-Lautstärkeanzeige (gilt auch für Profile mit „Windows-Lautstärke mit KnobFlyout-OSD“). Die Einstellungen zeigen dann nur, was noch wirkt (ohne Profile & Apps, Spotify, Browser-Addon), das Tutorial hat nur 5 Schritte (Willkommen, Media-Flyout, Look, Position, Alles bereit).
- **Gesteuerte Apps:** „Nur Apps mit Ton“ (Standard) oder „Alle Apps im Profil“.
- **Nur eine App steuern** (Seite **Profile & Apps** → Wechseln, Standard aus): Spielen mehrere Apps des aktiven Profils gleichzeitig (z. B. Spotify und ein Video im Browser), regelt der Knopf nur die gewählte. Für sie gelten dann auch das Media-Flyout, die Skip-Hotkeys und die Play/Pause-Taste, auch wenn sie gerade pausiert ist, bis sie beendet wird oder das Profil wechselt. Wählen: per **Hotkey** (nächste App), im **OSD** und über die **Quellen im Flyout** (ein Klick wählt nur aus, nichts wird pausiert oder gestartet). Im OSD je nach Einstellung **Klick** (die Karte zeigt „1/2“, ein Klick nimmt die nächste App), **App-Pills** (unter dem Inhalt der Karte, Klick wählt die App) oder **Mausrad**; das OSD bleibt stehen, solange die Maus darauf ist. Auch unter OSD → Design anpassen → Aufbau einstellbar. **Neu startende App:** „Wird gewählt“ (Standard) oder „Auswahl bleibt“. Kurze Stopps unter 10 s (Titelwechsel) zählen nicht als Neustart. **Mehrere Videos im selben Browser** (z. B. ein Stream und ein Tutorial in Firefox): Mit der Browser-Erweiterung (ab 1.3) zählt jedes spielende Video als eigene App, auch in den Pills (Titel des Videos) und in den Quellen im Flyout. Für das gewählte gelten Knopf, Play/Pause, Skip und Flyout (Titel, Vorschaubild und Zeitleiste kommen dann von der Erweiterung; Windows kennt je Browser nur das zuletzt gestartete Video). Meldet eine Seite Windows kein Cover (z. B. Jellyfin bei Videos), nimmt das Flyout das Standbild des Videos von der Erweiterung (ab 1.3.1).
- **Leere Profile überspringen:** Wechsel nur zu Profilen mit laufenden Apps.
- **Automatisch wechseln** (Seite **Profile & Apps** → Wechseln, Standard aus): Spielt eine zugewiesene App los, wird ihr Profil aktiv. Spielen mehrere, zählt die zuletzt gestartete; endet die Wiedergabe, bleibt das Profil. Ein Wechsel per Profil-Hotkey hält, bis wieder eine App neu losspielt. Aufklappen: **Auslöser** „Jeder hörbare Ton“ (auch Spiele und Discord; Töne unter 1,5 s wie Benachrichtigungen zählen nicht) oder „Nur Medien-Wiedergabe“ (was im Media-Flyout spielt), **Profil-OSD anzeigen** ein/aus. Auslöser **Medien-Priorität**: Medien (z. B. Spotify, ein Video) behalten den Knopf, auch wenn ein Spiel startet. Erst wenn die Medien eine Weile pausiert sind (**Medienquelle gilt als inaktiv nach** 5, 10 (Standard), 20 oder 30 s), wechselt es zum laufenden Spiel; spielen die Medien wieder, wechselt es zurück (**Zurück zur Medienquelle, wenn sie wieder spielt**, Standard an). Kurze Stopps lassen es nicht hin und her springen.

## OSD (Lautstärke-Anzeige)

Das OSD erscheint beim Drehen, beim Profilwechsel, bei Feststelltasten und beim Positionswechsel. Den Text der Feststelltasten (Feststelltaste, Nummernblock, Rollen) kannst du unter **Allgemein → Feststelltasten anzeigen** (aufklappen) selbst wählen. Werden mehrere Apps geändert, steht die erste mit „+N“ da.

- An / aus, Anzeigedauer 0,5–10 s
- **Design:** darunter **Eigene Designs** (Design, Aufbau, Farben, Deckkraft und Ecken unter einem Namen speichern) und **Farbprofil**
- **Design anpassen** öffnet einen Editor mit Vorschau aller vier Karten oben und den Reitern **Design · Vorlage · Aufbau · Farben · Deckkraft**. Wie beim Media-Flyout ist alles ein Entwurf und wird mit **Als eigenes Design speichern** gesichert:
  - **Design:** alle Designs als Kacheln mit Vorschau; ein Klick wechselt das Design (wie die Auswahl auf der Seite, gilt mit „Speichern“), danach geht es mit diesem Design weiter
  - **Vorlagen:** Standard, Kompakt (ohne App-Namen), Minimal (nur das Nötigste), Gespiegelt
  - **Aufbau:** **Größe der Karten** 60–200 % (alles wächst gleichmäßig mit, das Design bleibt gleich). Je Karte (Lautstärke, Profil, Feststelltaste, Position) alle Teile wie Symbol, Name, Leiste, Zahl oder An/Aus: Pfeile ändern die Reihenfolge (oben in der Liste = links auf der Karte), der Schalter blendet ein Teil aus, aufgeklappt stellt man seine **Größe** ein (50–250 %, bei der Leiste **Dicke** und **Länge**); wird ein Teil größer, wird die Karte höher. **Ausrichtung** für alle Karten: wie im Design, links, mittig oder rechts
  - **Farben** des gewählten Designs: Hintergrund, Text, Nebentext, Akzent, Knopf-Fläche, Leiste und Rand einzeln; beim Design „Eigenes“ seine ausführlichen Farben samt Positions-Karte
  - **Deckkraft** von Hintergrund und Text/Symbolen (bei den älteren Designs auch die Ecken), gespeichert mit dem eigenen Design
- Ecken bei den älteren Designs
- **Farbprofile** sind für OSD und Media-Flyout dieselben und passen in jedes Design. Die Zeile **Farbprofil** wählt eins aus (↺ = Farben des Designs, Mülleimer löscht das gewählte nach einer Rückfrage); mit **Farbprofile für OSD und Flyout gemeinsam** gilt ein gewähltes Profil für beide zugleich. Neue Farbprofile entstehen in **Design anpassen** → Farben bzw. **Beide Farben anpassen** über **Als Farbprofil speichern …**; dort wendet die Auswahl ein Profil gleich an
- Deckkraft getrennt für Hintergrund (0–100 %) und Text/Symbole (20–100 %) – bei allen Designs, auch fürs Neue-App-Popup; einstellbar in **Design anpassen** → Deckkraft
- 👁-Knopf neben dem Design: Live-Vorschau aller Ansichten neben dem Einstellungsfenster

## Media-Flyout

Das Media-Flyout erscheint bei einem Titelwechsel und wenn die Wiedergabe startet oder pausiert – für jede App, die ihre Medien an Windows meldet (Spotify, Browser, Mediaplayer, …).

- **Inhalt:** App-Name und Logo, Cover, Titel und Interpret, Fortschrittsleiste mit Zeiten, Zurück / Play-Pause / Weiter, Skip-Knöpfe ±
- **Vorschauen beim Überfahren auf YouTube** (Startseite, Suche) zeigen kein Flyout: Nach einem pausierten Video meldet der Browser die stumme Vorschau an Windows als „spielt“; mit verbundener Browser-Erweiterung erkennt KnobFlyout, dass das Hauptvideo des Tabs weiter pausiert, und übergeht das
- **Quellen:** spielen mehrere Apps gleichzeitig, gibt es einen Eintrag je App – Klick schaltet um. Sie lässt sich abschalten, ebenso das Pause-Zeichen neben spielenden Quellen und bei Material You das Häkchen an der gewählten Quelle (**Design anpassen** → Aufbau → Quellen). Media-Flyout → **Quellen**: **höchstens 4, 3 oder 2** (Standard 4) – die zuletzt gespielten (spielende zuerst, die gerade gezeigte bleibt immer dabei, geschlossene verschwinden sofort); gilt auch für „Quelle wechseln“. **Inaktive ausblenden nach** Nie (Standard), 1, 5, 15 Min. oder 1 Std., darunter **Eigene Zeit** für jede Minutenzahl bis 1440 (0 = nie): eine Quelle, die so lange nicht gespielt hat, verschwindet aus dem Flyout (die gezeigte bleibt); mit **Ausblenden nur für Browser-Tabs** gilt das nur für Browser-Videos, andere Apps bleiben. **Browser-Videos einzeln** (bei „Nur eine App steuern“, Standard an): aus = ein Eintrag je Browser. Lange Namen werden gekürzt („…“), damit die Quellen nie aus dem Flyout ragen. Welche Quelle das Flyout zeigt: beim Start eine, die gerade spielt; spielt später eine andere neu los, während die gezeigte pausiert ist, zeigt es die neue (nicht, wenn du die gezeigte per „Quelle wechseln“ gewählt hast; bei „Nur eine App steuern“ nur, wenn sie zur gewählten App gehört). Meldet ein Browser die Zeitleiste erst später oder gar nicht, erscheint sie nachträglich bzw. kommt von der Browser-Erweiterung (ab 1.3), Springen eingeschlossen. **Feste Quellen (immer da, zusätzlich):** Quellen anklicken, die immer in der Leiste bleiben sollen, z. B. Spotify; sie kommen zu „Höchstens“ dazu und werden nie als inaktiv ausgeblendet
- **„…“-Menü** (Einträge wählbar unter Media-Flyout → „…“-Menü, als Kacheln in den Gruppen Wiedergabe, Quellen, Schalter im Menü, Skip und Anzeige, Position und Fenster; Klick auf eine Kachel nimmt den Eintrag ins Menü auf oder heraus): Zufallswiedergabe, Wiederholen, Nächste Quelle, Browser-Videos einzeln an/aus, Quelle wechseln (Umschalten / Nur wählen), Höchstens 2/3/4 Quellen, Dauerhaft anzeigen an/aus (für die App, die gerade spielt), Browser-Erweiterung an/aus, Skip-Hotkeys an/aus, Skip nur bei Wiedergabe an/aus, Skip-Weite (5/10/15/30 s), Skip-Hotkey halten (Einmal / Weiter skippen / Vorspulen), Tempo beim Vorspulen (2×/4×/8×), Anzeigedauer (3/5/8/15/30 s), Mit der Maus verschieben an/aus, Angeheftet lassen, Position speichern, Nächste Position, Position zurücksetzen, Einstellungen öffnen, Ausblenden. Einträge mit mehreren Werten zeigen den Wert rechts; ein Klick schaltet weiter, das Menü bleibt dabei offen. Auf Wunsch öffnet auch ein **Rechtsklick aufs Flyout** das Menü (Media-Flyout → „…“-Menü). **Ausblenden, wenn die Maus weg ist** (Media-Flyout → „…“-Menü: Nie, 3, 5 (Standard) oder 10 s): Das offene Menü schließt sich von selbst, wenn die Maus so lange nicht darüber ist.
- **Dauerhaft anzeigen** (Seite **Media-Flyout** → **Dauerhaft anzeigen**): Klick die Programme an, bei denen es stehen bleiben soll, zum Beispiel Spotify. Du wählst, ob es **beim Abspielen** steht (bei Pause blendet es aus) oder **solange geöffnet** (auch pausiert). Spielt ein anderes Programm los, zeigt das Flyout das kurz an und verschwindet; es kommt zurück, wenn dieses Programm aufhört. Mit Position **Eigene** hat es eine eigene Stelle, gewählt per Kachel oder durch Ziehen des Flyouts; es hängt dann nicht am OSD, und das OSD weicht ihm aus. Das gilt für alle Designs.
- **Optionen:** an / aus, Anzeigedauer 2–30 s, Fortschrittsleiste, Skip-Knöpfe ±, Deckkraft getrennt für Hintergrund und Text/Symbole (in **Design anpassen** → Deckkraft)
- **Jedes Design anpassen:** Aussehen → **Design anpassen** öffnet einen Editor mit Vorschau oben (die Quellen stehen dort immer; **Live-Flyout** schaltet auf das, was wirklich läuft, mit wirkenden Knöpfen; beim OSD folgt mit **Live-OSD** die Lautstärke-Karte dem echten Knopf; **Dauerhaft auf dem Bildschirm** zeigt OSD und Flyout mit dem Entwurf an ihrer echten Stelle, bis man es ausschaltet oder die Seite verlässt) und den Reitern **Vorlage · Aufbau · Farben · Deckkraft · Hintergrund**, für jedes Design, zum Beispiel Dynamic Island oder Gaming-HUD:
  - **Alles hier ist ein Entwurf:** Weder die Voreinstellung noch eine Vorlage wird verändert. Gespeichert wird mit **Als eigenes Design speichern**; verlässt du die Seite mit ungespeicherten Änderungen, fragt KnobFlyout, ob du speichern oder ohne Speichern verlassen willst
  - **Design** (erster Reiter): alle Designs als Kacheln mit Vorschau, ein Klick wechselt das Design (gilt mit „Speichern“). Die Vorschau oben hat eine feste Höhe: Flyout bzw. OSD stehen darin in echter Größe (verkleinert nur, wenn sie nicht hineinpassen), das Menü darunter verrutscht beim Ändern der Größe nicht, und die Größe gleitet weich auf den neuen Wert
  - **Größe:** unter Aufbau **Größe des Flyouts** 60–200 % (alles wächst gleichmäßig mit), dazu die Größe einzelner Teile: App-Zeile, Interpret, Zeitleiste (Dicke und Länge), Zeiten, Quellen und „…“-Knopf; Cover, Titel und Knöpfe mit ihren eigenen Reglern
  - **Vorlagen** als Startpunkt: Standard, Kompakt, Minimal, Großes Cover (die Farben bleiben). ↺ neben einem Wert setzt ihn auf die gewählte Vorlage zurück
  - **Eigene Designs** enthalten Aufbau, Deckkraft, Ecken, Farben und den Cover-Hintergrund. Wählen und löschen: Seite **Media-Flyout** → **Eigene Designs**. Ein gewähltes Design bearbeitest du hier weiter, gleicher Name überschreibt
  - **Was soll zu sehen sein?** – alle Bereiche in der Reihenfolge des Flyouts: App-Zeile, Titel und Cover, Zeitleiste, Quellen, Knöpfe. Schalter blendet einen Bereich ein oder aus, ↑ ↓ ändert die Reihenfolge, Klick auf die Zeile zeigt mehr
  - einzelne Elemente als Kacheln an/aus: Titel, Interpret, Cover · Zurück, Skip ±, Play/Pause, Weiter, „…“
  - dazu Cover-Platz und -Größe, Titelgröße, Zeiten, „…“ oben rechts, Knopfgröße und Ausrichtung; runde oder flache Knöpfe bei ModernFlyouts, Windows 11 und „Eigenes“
  - **Farben** bei jedem Design: Hintergrund, Text, Nebentext, Akzent, Knöpfe, Leiste und Rand einzeln, jede fest oder aus dem Cover (Bild-Knopf); ↺ setzt eine Farbe auf das Design zurück. Der Hardware-Regler hat dazu seine Display-Farben. Die Wellen von Dynamic Island und die Grundfarbe von Material You folgen dem Cover, bis du eine feste Farbe wählst. Farbprofile gelten für alle Flyout-Designs
  - **Hintergrund:** Cover als unscharfer Hintergrund, Unschärfe und Abdunkelung einstellbar. Gehört zum Design: eine Voreinstellung zeigt es ohne
  - Manches gehört fest zum Design: Es lässt sich ausschalten, aber nicht verschieben, etwa die Zeitleiste im Display des Hardware-Reglers

## Position

Seite **Position**:

- **Anordnung:** Getrennt · Media-Flyout über dem OSD · Media-Flyout unter dem OSD. Zusammen bewegen sich beide als ein Block.
- **Platz auf dem Bildschirm:** Vorschau jedes Bildschirms mit 9 Kacheln (oben / Mitte / unten × links / Mitte / rechts) oder „Eigene Position“. Bei „Getrennt“ eine Auswahl für beide: **Linksklick setzt das Flyout, Rechtsklick das OSD** (auch auf „Eigene Position“); die Kacheln zeigen, was wo liegt. Das Dropdown (jeder Bildschirm einmal, der Hauptbildschirm mit „(Haupt)“) wählt den angezeigten Bildschirm, ein Klick setzt das Teil auf diesen Bildschirm; liegt eins auf einem anderen, steht das unter der Vorschau. Ein Klick auf eine Kachel zeigt OSD und Flyout kurz an dieser Stelle; in den Kacheln ist das OSD blau, das Flyout gelb.
- **Position testen:** zeigt beide kurz genau dort, wo sie erscheinen werden.
- **Gespeicherte Positionen:** oben **+ Neue Position** und die Nummern der gespeicherten, darunter die Bildschirme als Knöpfe (die Bildschirme, auf denen eine Position liegt, leuchten: gelb = Flyout, blau = OSD) und die Kacheln. Eine neue Position entsteht erst nach **+ Neue Position** und einem Klick auf eine Kachel (bei „Getrennt“: Linksklick Flyout, Rechtsklick OSD) und bekommt die nächste Nummer. Klick auf eine Nummer wählt sie und zeigt sie kurz auf dem Bildschirm; ein Klick auf eine Kachel ändert sie dann. Ist beim Öffnen der Einstellungen nichts gewählt, legt der erste Kachel-Klick eine neue Position an. **Position n löschen** entfernt die gewählte, **Aktuelle Position übernehmen** speichert, wo OSD und Flyout gerade stehen (auch eine mit der Maus gezogene Stelle). Durchschalten durch Halten des Profil-Hotkeys. Positionen, die per Kachel angelegt wurden, werden immer aus Kachel und Bildschirm berechnet und stimmen so nach jedem Auflösungswechsel; nur eigene (mit der Maus gezogene) Positionen werden umgerechnet.
- **Position zurücksetzen** (Erweitert), falls etwas außerhalb des Bildschirms liegt.

OSD und Flyout bleiben immer im Bildschirm, halten die Taskleiste frei (auch eine automatisch ausgeblendete) und überlappen sich nicht. Nach einem Auflösungs- oder Bildschirmwechsel werden eigene Positionen automatisch umgerechnet. KnobFlyout merkt sich die genauen Positionen je Bildschirm-Aufbau (bis zu 8): Ändert ein Spiel kurz die Auflösung oder fällt ein Bildschirm weg, kommen sie danach unverändert zurück, statt immer wieder umgerechnet zu werden. Jede Umrechnung und jede Änderung der gespeicherten Positionen steht im Protokoll.

## Designs

| OSD | **Anzeige:** an / aus, Anzeigedauer, per Klick ausblenden · **Aussehen:** Design (anpassbar: Aufbau jeder Karte, Farben, Deckkraft, Vorlagen, eigene gespeicherte Designs) |
|---|---|
| ModernFlyouts (Standard) | ModernFlyouts (Standard) |
| Windows 11 | Windows 11 |
| Eigenes (eigene Farben) | Eigenes (eigener Aufbau und Farben) |
| Dynamic Island | Dynamic Island |
| macOS | macOS |
| Material You (Windows-Akzentfarbe) | Material You (Farbe aus dem Cover) |
| Gaming-HUD | Gaming-HUD |
| Hardware-Regler | Hardware-Regler |
| Drehknopf (schlichter Knopf mit Pegel-Bogen, ohne Display) | Drehknopf |

OSD- und Media-Flyout-Design sind unabhängig wählbar. Alle Einstellungen zum Aussehen stehen zusätzlich gesammelt auf der Seite **Design**. Dort führt **Beide Farben anpassen** auf eine Seite mit allen vier OSD-Karten und dem Flyout oben (mit Live-OSD, Live-Flyout und Dauerhaft auf dem Bildschirm) und den Farben beider: **Gleiche Farben für OSD und Flyout** stellt beide mit einer Farbreihe gleichzeitig ein (beim Einschalten übernimmt das OSD die Farben des Flyouts), ausgeschaltet stehen die Farben beider getrennt untereinander. Die Farben gelten mit „Speichern“; behalten lassen sie sich als Farbprofil (bei OSD und Flyout je eine Auswahl). ↺ neben einer Einstellung setzt sie auf den Standard zurück. Eigene Designs und Farbprofile werden erst nach einer Rückfrage gelöscht. Unten rechts nimmt der Knopf **↶** (Rückgängig) alle noch nicht gespeicherten Einstellungen zurück (ein Entwurf in „Design anpassen“ bleibt), ausgegraut, solange nichts offen ist.

## Spotify (optional)

Ohne API steuert KnobFlyout Spotify wie jede andere App über den Windows-Mixer. Mit der Spotify Web API ändert es stattdessen Spotifys eigenen Lautstärkeregler. Dafür ist **Spotify Premium** nötig.

Einrichten (Seite **Spotify**, dort Schritt für Schritt erklärt):

1. Das [Spotify-Developer-Dashboard](https://developer.spotify.com/dashboard) öffnen und „Create app“ klicken.
2. Als Redirect-URI genau **`http://127.0.0.1:5000/callback/`** eintragen (in den Einstellungen gibt es dafür einen Kopieren-Knopf).
3. „Web API“ ankreuzen und speichern.
4. Client ID und Client Secret in KnobFlyout eintragen.
5. **Verbinden** klicken, im Browser zustimmen – danach prüft **Testen** die Verbindung.

Der Token liegt in `.spotify_cache` im Programmordner. Für Spotify gibt es eine eigene Schrittweite (Standard 4 %).

## YouTube in Firefox und Chrome (optional)

Normalerweise ändert der Knopf die ganze Browser-Session im Windows-Mixer. Mit der YT-Bridge ändert er stattdessen den Lautstärkeregler des **YouTube-Players** – nur das Video, nicht den restlichen Browser. Das geht ohne Fokus, mit YouTube im Hintergrund-Tab und bei minimiertem Fenster, auch während Werbung, bei Shorts und im Miniplayer.

- Gilt, solange in dem Browser ein YouTube-Video **spielt** und der Browser im aktiven Profil ist. Sonst regelt der Knopf den Browser wie bisher über den Mixer.
- Firefox, Chrome und Opera / Opera GX (nutzen die Chrome-Erweiterung) können gleichzeitig verbunden sein; jede Browser-Session im Mixer (`firefox.exe`, `chrome.exe`, `opera.exe`) regelt YouTube im jeweiligen Browser.
- Mehrere YouTube-Tabs spielen: der zuletzt gestartete gewinnt. Stumm schaltet YouTubes eigenes Stumm. Schrittweite = normale Schrittweite.
- Das OSD zeigt dann **YouTube** statt des Browsers.
- **Skip** (Hotkeys und ±-Knöpfe) springt direkt im Video (Erweiterung ab 1.2), auch wenn der Browser Windows keine Zeitleiste meldet. Livestreams, Netflix und ältere Erweiterungen skippen wie bisher über Windows.
- **Mehrere Videos im selben Browser** (Erweiterung ab 1.3, mit **Nur eine App steuern**): jedes Video lässt sich einzeln wählen, pausieren, skippen und im Flyout anzeigen, siehe Profile & Apps.

Einrichten (Seite **YouTube**, Details in der [README in `Browser`](Browser/README.md)):

1. **Firefox:** auf der Seite [Releases](../../releases) die signierte `.xpi` anklicken und die Installation bestätigen.
2. **Chrome, Opera, Opera GX:** den Ordner `Browser/chrome` aus diesem Repo holen, dann `chrome://extensions` bzw. `opera://extensions` → Entwicklermodus → **Entpackte Erweiterung laden** → diesen Ordner wählen. Danach offene YouTube-Tabs neu laden.
3. **Lautstärke im YouTube-Player regeln** einschalten und **Speichern**. Der Status zeigt je Browser, wann seine Erweiterung verbunden ist.

Die Erweiterungen sprechen nur lokal mit KnobFlyout (`ws://127.0.0.1:8975`, angenommen werden nur Verbindungen von Browser-Erweiterungen).

## Einstellungen im Überblick

Öffnen per Linksklick auf das Symbol in der Taskleiste, über Rechtsklick → **Einstellungen** oder indem du KnobFlyout noch einmal startest. Änderungen gelten nach **Speichern**; der Knopf ist ausgegraut, bis sich etwas geändert hat (Sprache und Theme gelten sofort).

**Suche** oben neben den drei Strichen: findet jede Einstellung nach Titel, Abschnitt, Seite oder einem Wort aus ihrer Beschreibung, auch mit Tippfehlern, ohne Umlaute oder mit verwandten Begriffen (z. B. „darkmode“ → Hell oder dunkel). Pfeiltasten + Enter oder Klick öffnet die Seite, klappt die Karte auf und hebt sie kurz hervor.

**Reiter:** Lange Seiten sind oben in Reiter aufgeteilt, so passt jeder Teil auf einen Bildschirm. Der gewählte Reiter bleibt, solange das Fenster offen ist (←/→ wechselt zwischen den Reitern). Suche und Tour schalten von selbst in den richtigen Reiter.

| Seite | Inhalt |
|---|---|
| Allgemein | **Darstellung:** Sprache, hell oder dunkel, Design der Einstellungen (Klassisch, Mitternacht mit Verlauf aus zwei eigenen Farben, Farbkacheln hell oder dunkel; auch im Tutorial unter „Such dir einen Look aus“), Animationen an / aus · **Verhalten:** Lite-Modus (+ OSD anzeigen), Feststelltasten, Zuweisungs-OSD an / aus, Windows-Flyout ausblenden (nur Windows 10: die Lautstärke- und Media-Anzeige von Windows), mit Windows starten · **Hilfe:** Tutorial, Tour, Einstellungen neu laden · **Tray-Menü:** Einträge im Tray-Menü |
| Lautstärke | Schrittweite, Schrittweite Spotify, eigene Hotkeys für Lauter / Leiser / Stumm, Maus-Modus + Hotkey dafür |
| Profile & Apps | **Wechseln:** Profil-Hotkey, gesteuerte Apps, nur eine App steuern, leere Profile überspringen, automatisch wechseln · **Profile:** Profile bearbeiten, Überblick · **Neue Apps:** Zuweisungs-OSD an / aus, automatisch einsortieren, Zuweisen-Hotkeys · **Apps:** App-Liste mit Profil-Zuweisung, ignorierte Apps |
| OSD | An / aus, Anzeigedauer, per Klick ausblenden, Design (anpassbar: Aufbau jeder Karte, Farben, Deckkraft, Vorlagen, eigene gespeicherte Designs) |
| Media-Flyout | An / aus, Anzeigedauer, dauerhaft anzeigen, „…“-Menü, Design (anpassbar, mit Farben, Deckkraft, Vorlagen, Cover-Hintergrund und eigenen gespeicherten Designs), Skip-Hotkeys, Gesten |
| Position | **Platz:** Anordnung, Platz auf dem Bildschirm, testen · **Verschieben:** mit der Maus verschieben, gespeicherte Positionen · **Erweitert:** Position in Pixeln, zurücksetzen |
| Design | Alle Einstellungen zum Aussehen an einem Ort: **Theme** · **OSD** · **Media-Flyout** · **OSD und Flyout** |
| Hotkeys | Alle Hotkeys und Halte-/Doppeldruck-Zeiten an einem Ort: **Lautstärke** · **Profil** · **Skip** · **Mediengesten** · **Eigene Hotkeys** |
| Spotify | Anleitung, verbinden, testen, trennen |
| YouTube | YouTube-Player in Firefox und Chrome an / aus, Verbindungsstatus und Version der installierten Erweiterung je Browser (aus dem Browserprofil gelesen, geht mit jeder Version der Erweiterung), Anleitung |
| Info | Pfade von Konfiguration und Protokoll, Klick öffnet den Ordner |

## Dateien

Alle Dateien liegen im Programmordner (Standard `%LocalAppData%\Programs\KnobFlyout`):

| Datei | Inhalt |
|---|---|
| `KnobFlyout.exe` | Das Programm |
| `config.json` | Alle Einstellungen |
| `.spotify_cache` | Spotify-Token (nur mit Spotify-API) |
| `knob_service.log` | Protokoll für die Fehlersuche |
| `uninstall.cmd` | Deinstallation (wird auch von „Installierte Apps“ benutzt) |

Für einen Neuanfang mit Standard-Einstellungen KnobFlyout beenden und `config.json` löschen.

## Aus dem Quellcode bauen

Voraussetzungen: Windows, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
# Starten (Debug)
dotnet run --project KnobFlyout

# Portable einzelne exe → publish\KnobFlyout.exe
publish.bat

# Setup → dist\KnobFlyout-Setup.exe (veröffentlicht die App automatisch mit)
dotnet build Installer\KnobFlyoutSetup.csproj -c Release
```

Aufbau:

| Ordner | Inhalt |
|---|---|
| `KnobFlyout/` | Die App (WPF, .NET 8) – `Audio/` (Sessions, Spotify), `Input/` (Tastatur-Hook), `Osd/` (OSD, Media-Flyout, Designs), `Media/` (Windows-Mediensitzungen), `Settings/`, `Tray/`, `Config/` |
| `Installer/` | Setup-Assistent (WinForms, .NET Framework 4.8) mit eingebetteter App |

Gebaut mit [NAudio](https://github.com/naudio/NAudio) (Audio-Sessions), [Hardcodet NotifyIcon](https://github.com/hardcodet/wpf-notifyicon) (Tray-Symbol) und der Windows-Mediensteuerung (GSMTC).

## Danksagung

- Aussehen und Media-Flyout angelehnt an [ModernFlyouts](https://github.com/ModernFlyouts-Community/ModernFlyouts).
- Entstanden als Python-Werkzeug (*KnobEarTrumpet*), danach nach C#/WPF portiert.
