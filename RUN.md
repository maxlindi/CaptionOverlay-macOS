# CaptionOverlay
Live-Untertitel für alles, was der PC abspielt (Whisper, lokal). Quelle: github.com/bergi9/CaptionOverlay v0.1.1, hier angepasst.

## Anpassung (ki-machine)
Neuer Anzeigemodus **Fast Reading** (RSVP, Wort für Wort): ein Wort an fester Stelle, roter Ankerbuchstabe in der Mitte,
Tempo 250 Wörter/min (Settings > Overlay), Pausen an Komma/Punkt, längere Wörter länger, holt auf wenn die Warteschlange voll ist.
Settings > Overlay: oben Moduswahl (Caption / Fast Reading / Kombiniert), darunter eine Live-Vorschau (`Settings/OverlayPreview.cs`), darunter nur die Einstellungen des gewählten Modus. Kombiniert: oben Fast Reading, unten ganzer Satz. Code: `src/CaptionOverlay.App/Overlay/OverlayViewModel.cs` (Abschnitt "Word by word"), `OverlayWindow.xaml` (WordHost).

## Start (angepasste Version)
    C:\ki-machine\tools\CaptionOverlay\src\CaptionOverlay.App\bin\Debug\net10.0-windows\win-x64\CaptionOverlay.exe

Neu bauen:
    C:\ki-machine\tools\CaptionOverlay\dotnet\dotnet.exe build C:\ki-machine\tools\CaptionOverlay\CaptionOverlay.slnx

Original (unverändert, portabel): `app\CaptionOverlay.exe`. Nur eine Instanz gleichzeitig.
.NET 10 SDK liegt lokal in `dotnet/` (nichts global installiert).
Hotkeys: Ctrl+Alt+C verschieben/Größe, Ctrl+Alt+P Pause, Ctrl+Alt+X leeren.
