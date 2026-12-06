# CaptionOverlay
Live-Untertitel für alles, was der PC abspielt (Whisper, lokal). Quelle: github.com/bergi9/CaptionOverlay v0.1.1, hier angepasst.

## Anpassung (ki-machine)
Neuer Anzeigemodus **Fast Reading** (RSVP, Wort für Wort): ein Wort an fester Stelle, roter Ankerbuchstabe in der Mitte,
Tempo 250 Wörter/min (Settings > Overlay), Pausen an Komma/Punkt, längere Wörter länger, holt auf wenn die Warteschlange voll ist.
Settings > Overlay: oben Moduswahl (Caption / Fast Reading / Kombiniert), darunter eine Live-Vorschau (`Settings/OverlayPreview.cs`), darunter nur die Einstellungen des gewählten Modus. Kombiniert: Fast Reading läuft *im* Untertitel – ganzer Satz sichtbar, das gerade gelesene Wort ist markiert (Pille, roter Ankerbuchstabe), noch nicht gelesene Wörter sind gedimmt, Emotionen (laut = größer/fett/gelb, leise = kleiner/blass, Pausen als Punkte vor dem Wort) stehen direkt in den Wörtern. Code: `Overlay/InlineWords.cs`, Wortstile in `OutlinedTextBlock.cs` (Runs), Lesecursor in `OverlayViewModel.cs` (`RefreshRuns`). Code: `src/CaptionOverlay.App/Overlay/OverlayViewModel.cs` (Abschnitt "Word by word"), `OverlayWindow.xaml` (WordHost).

## Start (angepasste Version)
    C:\ki-machine\tools\CaptionOverlay\src\CaptionOverlay.App\bin\Debug\net10.0-windows\win-x64\CaptionOverlay.exe

Neu bauen:
    C:\ki-machine\tools\CaptionOverlay\dotnet\dotnet.exe build C:\ki-machine\tools\CaptionOverlay\CaptionOverlay.slnx

Original (unverändert, portabel): `app\CaptionOverlay.exe`. Nur eine Instanz gleichzeitig.
.NET 10 SDK liegt lokal in `dotnet/` (nichts global installiert).
Hotkeys: Ctrl+Alt+C verschieben/Größe, Ctrl+Alt+P Pause, Ctrl+Alt+X leeren.

## Dynamische Untertitel (Fast Reading)
Für Gehörlose: Pausen und Lautstärke werden sichtbar. Laute Wörter erscheinen größer, gelb und fett mit Pop-Animation (sehr laute wackeln), leise kleiner und blasser; Sprechpausen innerhalb eines Satzes erscheinen als Punkte (• • •).
Messung aus dem Audio, nicht aus dem Erkenner: `Core/Prosody/ProsodyAnalyzer.cs` (Pausen/Lautstärke je Wort, Wörter nach Länge auf die Sprechzeit verteilt), `ProsodyTracker.cs` (Betonung relativ zur Sprecher-Grundlautstärke). Anzeige: `App/Overlay/WordEffects.cs`. Schalter: Settings > Overlay > Fast Reading (Lautstärke zeigen, Pausen zeigen). Fast Reading und Kombiniert (dort direkt in den Caption-Zeilen).


## Mikrofon + Dock-Effekt (Tonhöhe)
Settings > Audio: in der Geräteliste stehen jetzt auch Mikrofone (🎤). Ein Mikrofon gewählt = Untertitel von der eigenen Stimme statt System-Audio (`WasapiLoopbackSource` erkennt am Gerät, ob Loopback oder Aufnahme).
Caption-Modus: Buchstaben wachsen mit der Tonhöhe wie Dock-Icons (Settings > Overlay > "Dock-Effekt"). Code: `Core/Prosody/PitchTracker.cs` (f0 per Autokorrelation), Tonhöhe je Wort in `WordCue.Pitch` (relativ zum Satzmedian, ±4 Halbtöne = voll), `App/Overlay/DockLetters.cs` (Glockenkurve über Nachbarbuchstaben), `OutlinedTextBlock.LetterScales` (weiches Überblenden 220 ms). Nur im Modus Caption, nicht in Combined.
Mikrofon-IDs: `captionoverlay-cli devices`. Settings-Backup vor der Änderung: `%APPDATA%\CaptionOverlay\settings.json.bak`.

## Live-Untertitel (ruhig, wie Windows Live Captions)
Vorläufige Ergebnisse sehen aus wie fertige (kein Grau/Kursiv mehr). Stabilisierung: `OverlayViewModel.StableText` behält die Schreibweise schon gezeigter Wörter (Satzzeichen/Großschreibung der vorderen Wörter ändern sich nicht mehr ständig, nur die letzten zwei Wörter dürfen sich noch ändern, ab dem drittletzten wird die Zeichensetzung einmal übernommen). Neue/geänderte Buchstaben blenden weich ein (`OutlinedTextBlock.FadeIn`, 280 ms, nur Caption-Zeilen), bereits gelesener Text bleibt unverändert stehen.

## Nur eine App abhören (z. B. Telegram)
Settings > Audio: in der Geräteliste "Nur diese App: <Name>" wählen (🔊 = hat schon Ton gespielt, fehlt sie: "Aktualisieren"). Nimmt nur den Ton dieses Programms samt Unterprozessen auf, egal auf welchem Ausgabegerät; wartet, bis die App läuft. Zurück: "Systemstandard folgen".
Code: `src/CaptionOverlay.Core/Audio/ProcessLoopbackSource.cs` (NAudio Process-Loopback, ab Windows 10 2004), Settings-Wert `audio.deviceId = "app:<Prozessname>"`.

## Parakeet und andere GGUF-Modelle
Zweite lokale Erkennung neben Whisper: transcribe.cpp (MIT, Vulkan/CPU) für `*.gguf`. Settings > Modelle: "Parakeet v3" herunterladen > "Verwenden". Erkennt die Sprache selbst (25 europäische Sprachen).
Vor dem ersten Bauen einmal: `powershell -NoProfile -File scripts/fetch-transcribe.ps1` (legt die Bibliothek nach `native/transcribe`, nicht in Git).
Code: `Core/Transcription/TranscribeCppTranscriber.cs` (P/Invoke), Weiche `LocalTranscribers.cs`, Katalogeintrag in `catalog/models.json` (bleibt auch bei Online-Katalog erhalten).
Getestet nur mit Parakeet v3 Q8_0. Vergleich mit Whisper: `C:\ki-machine\projects\stt-vergleich`. Stand vor dem Einbau: `C:\ki-machine
otes\captionoverlay-stand-vor-parakeet.patch`.
