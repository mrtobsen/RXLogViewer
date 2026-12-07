# RX Log Viewer

Moderne Desktop-Anwendung in **C# (.NET 8, WPF, MVVM)** zum Analysieren, Filtern, Markieren und Durchsuchen von NLog-Logdateien.

## Features

- **Multi-Tab-Dokumente & Drag & Drop:** Beliebig viele Logdateien gleichzeitig in Tabs öffnen (per Drag & Drop überall im Editor, Multi-File-Drop oder `Strg+O`).
- **Import-Dialog mit Live-Vorschau & gespeicherten Profilen:** Vordefinierte Presets (`Standard NLog`, `Pipe`, `Semikolon`, `Tab`, `JSON-Zeilen`), eigenes NLog-Layout oder Regex inkl. Multi-Line-Zuordnung (Stacktraces/Systemmeldungen). Konfigurationen lassen sich speichern und als **★ Standard (Default)** für sofortiges Öffnen markieren.
- **Spaltenfilter & Zeitraum-Auswahl:** Kombinierbare Filter in jeder Spalte inkl. **Von/Bis-Zeitraum** (Datum & Uhrzeit), Level- und Logger-Mehrfachauswahl.
- **Volltextsuche:** Suche über alle Spalten und vollständige Systemmeldungen mit `Aa` (Groß-/Kleinschreibung), Filter-Modus und Treffernavigation (`F3` / `Umschalt+F3`).
- **Automatische Zeilenmarkierungen:** Regelbasierte farbliche Hervorhebung (tab-übergreifend) inkl. 1-Klick-Schnellmarkierung per Rechtsklick.
- **Bookmarks & Wert-Navigation:** Sprungpunkte (`★`, `Strg+B`, `F2` / `Umschalt+F2`) sowie Rechtsklick-Navigation *„Zum nächsten / vorherigen Vorkommen springen“* (in Tabelle & Detailtext).
- **Mehrfachauswahl & strukturiertes Kopieren:** `Strg+Klick` / `Umschalt+Klick` + `Strg+C` kopiert ausgewählte Zeilen chronologisch und mehrzeilig formatiert.
- **Light & Dark Mode:** Theme-Umschalter im `⚙ Einstellungen`-Menü mit lokaler Speicherung.

## Starten & Testen

```powershell
# Anwendung starten
dotnet run --project src\RXLogViewer\RXLogViewer.csproj

# Automatisierte Tests ausführen
dotnet test RXLogViewer.sln
```

Beispiel-Logdateien befinden sich im Ordner `samples/` und lassen sich in der App über `⚙ Einstellungen → 🧪 Beispiel-Log laden` testen.
