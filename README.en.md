# Sticker Layout for CorelDRAW

[Русский](README.md) · **English** · [MIT](LICENSE)

A Windows x64 macro for CorelDRAW 2026 that arranges stickers into blocks for roll printing and contour cutting. Select several roll widths to compare layouts for the same order. Calculations run locally.

**Compatibility** — CorelDRAW 2026 x64 with VBA has been tested. CorelDRAW 2024 and 2025 x64 with VBA are experimental. [Download installer v1.2.2](https://github.com/olegiy/coreldraw-sticker-layout/releases/download/v1.2.2/StickerLayout_Setup.exe) · [SHA-256](https://github.com/olegiy/coreldraw-sticker-layout/releases/download/v1.2.2/StickerLayout_Setup.exe.sha256).

Version 1.2.2 makes numeric fields narrower and adds icons beside the layout settings. Click a roll icon to include a preset or custom width. A blue icon with a check mark means that width is included. Clicking a row selects and zooms to the source artwork in CorelDRAW.

## Prepare a job

1. Select whole designs or clear the selection to process the active page. Group the parts of each design. Cut contours can be on a separate layer and can include interior holes. Artwork without a contour is duplicated without adding a cut line.
2. Place the quantity next to each sample as a separate text object, such as **100**. Edit quantities in the table or paste a column with Ctrl+V. Check thumbnails and contour assignments. The default cut color names are CutContour and FlexCut.
3. Run **StickerCommand.RunLayout**, select roll widths and set the block height range, combined margins, spacing and 90° rotation. The installer, layout dialogs, and report support English and Russian. Diagnostic log files may contain Russian messages.
4. Choose new pages or place the output below the originals on the current page. Click **Lay Out**. Check actual quantities, repeats, spacing and cut alignment before saving the document manually.

## Choose a layout

| Setting | Result |
| --- | --- |
| Maximum fill off | Keeps the specified gap and minimizes overrun while completing rows |
| Maximum fill on | Fills available space and can vary positive gaps by ±25% to save material |
| MaxBlock | Creates a full block for each design and calculates repeats when a quantity is supplied |
| Small runs and remainders | Compatible remainders can share a page with at least 12 mm between designs |

A 990 mm roll with 50 mm combined margins leaves 940 mm of usable width. In a test with 100 stickers measuring 38.0002 × 29.0001 mm, a 300–500 mm height range and rotation enabled, the planner placed 106 stickers at a fixed 4 mm gap. Maximum fill placed 113 at 3 mm and reduced the occupied height by 4 mm.

Zero and negative gaps stay fixed. Turn off maximum fill when spacing is critical. The planner compares rectangular grids and stepped arrangements using bounding dimensions. It does not guarantee a global optimum for arbitrary shapes.

## Build and connect

Build requirements are CorelDRAW 2026 x64 with VBA, the .NET 10 SDK and Python 3.12. The script locates the official Corel.Interop.VGCore.dll through the Windows registry. Pass `-CorelInterop` to supply a different path. The compiler embeds the required COM interface definitions. The installer detects CorelDRAW 2024–2026 and lets you choose when several versions are installed. Versions 2024 and 2025 are experimental. Each Windows user profile uses one selected CorelDRAW version at a time.

```powershell
.\build.ps1 -Python 'C:\Python312\python.exe' -Test
```

Copy the contents of `sticker-layout-button\bin\portable` to `%LOCALAPPDATA%\OpenBot\CorelStickerLayout`. Keep `python-path.txt` pointing to your Python executable. In the VBA editor, create a standard module named **StickerCommand** in your GMS project and paste the [macro source](sticker-layout-button/setup/StickerCommand.bas). Save the project and assign **RunLayout** to a toolbar button. An [icon](deliverables/Иконка-раскладка-ряд.ico) is included.

## Testing and limitations

Start with a copy of your document. Recognition and planning run in batches of 10. **Stop** takes effect between operations. A blocked CorelDRAW call may delay cancellation. After stopping, inspect the document for incomplete blocks. Debug logs can contain file and object names.

[Python planner](coreldraw-roll-sticker-layout/scripts/plan_single_sticker.py) · [Application](sticker-layout-button) · [Tests](sticker-layout-button/checks) · [Installer sources](sticker-layout-button/setup)

Building the installer also requires a local OpenBotStickerLayout.gms template and runtime components. Supply the updated GMS path to setup/bundle/Pack.py when bundling from the application directory. The MIT license covers the project code. CorelDRAW and third-party components have their own licenses.

