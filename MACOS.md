# CaptionOverlay für macOS (Apple Silicon)

Fork von [bergi9/CaptionOverlay](https://github.com/bergi9/CaptionOverlay), umgebaut für macOS 13+ (M1–M4).

## Was anders ist als unter Windows
| Bereich | Windows | macOS |
|---|---|---|
| Oberfläche | WPF | Avalonia 12 |
| Audio | WASAPI / Prozess-Loopback | Swift-Helfer `captionaudio` (ScreenCaptureKit): Systemton, einzelne App, Mikrofon |
| Engine | whisper.cpp (Vulkan) + transcribe.cpp | transcribe.cpp (Metal) für GGUF-Modelle (Parakeet), whisper.cpp (CPU) für `.bin` |
| Empfohlenes Modell | Whisper Turbo | Parakeet TDT 0.6B v3 (Q8_0) |
| Tastenkürzel | RegisterHotKey | Carbon-Hotkeys (keine Berechtigung nötig) |
| Autostart | Registry Run | LaunchAgent |
| Geheimnisse (API-Keys) | DPAPI | AES-GCM, Schlüsseldatei mit Rechten 600 |

## Bauen (auf dem Mac)
Voraussetzungen: Xcode Command Line Tools (`xcode-select --install`), .NET 10 SDK.

```bash
bash scripts/build-mac.sh 0.1.0
open dist/CaptionOverlay.app
```
Ergebnis: `dist/CaptionOverlay.app` und `dist/CaptionOverlay-0.1.0-macos-arm64.zip`.
Alternativ baut der GitHub-Workflow `.github/workflows/macos.yml` die ZIP auf einem Mac-Runner.

## Erster Start
1. App ist nicht notarisiert: Rechtsklick → **Öffnen** (einmalig).
2. Berechtigung **Bildschirm- & Systemaudioaufnahme** erlauben (Systemeinstellungen → Datenschutz & Sicherheit). Es wird nur Ton aufgenommen, nie das Bild. Für das Mikrofon zusätzlich **Mikrofon**.
3. Die App erscheint als Symbol in der Menüleiste (kein Dock-Symbol).

## Stand / ehrlich
- Kern (Pipeline, Modelle, Erkennung, Einstellungen) ist plattformfrei und getestet (216 Tests).
- Oberfläche wurde auf Windows mit Avalonia geprüft; Audio-Helfer, Metal-Engine, Overlay-Fensterlevel und Hotkeys sind für macOS geschrieben, aber **noch nicht auf einem echten Mac getestet**.
- Firefox-Tabs einzeln abhören geht auch hier nicht (Ton kommt vom Hauptprozess).
