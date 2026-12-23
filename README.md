# NCCAM Hole Counter

[![Checks](https://github.com/FragmentedCoder/nccam-hole-counter/actions/workflows/checks.yml/badge.svg)](https://github.com/FragmentedCoder/nccam-hole-counter/actions/workflows/checks.yml)
[![CodeQL](https://github.com/FragmentedCoder/nccam-hole-counter/actions/workflows/github-code-scanning/codeql/badge.svg)](https://github.com/FragmentedCoder/nccam-hole-counter/actions/workflows/github-code-scanning/codeql)
[![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)](#installing)
[![.NET Framework 4.8](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)](#building-from-source)
[![C# 5](https://img.shields.io/badge/C%23-5-512BD4)](#building-from-source)
[![Reads Excellon NC programs](https://img.shields.io/badge/reads-Excellon%20NC-555555)](#how-the-holes-are-counted)

A small Windows program that replaces the hole count of **NC-CAM 6** (FASTechnologies).
It reads the NC drill and mill programs (`123x456-b-601`, `234x567-f-a1`, …) and lists
the holes per tool and hole size, like NC-CAM did, with a picture of the panel.

## Installing

Copy **`dist\NCCAM Hole Counter.exe`** to the PC (any folder, a USB stick or a network share).
If you don't have the file, run `build.cmd`, or sign in to GitHub, open the newest green run under
**Actions → Checks** and download *NCCAM Hole Counter* at the bottom of the page.
Nothing to install: it runs on Windows 10 and 11, which already include the
.NET Framework 4.8 it needs.

## Using it

1. **Open files** or **Open folder**, or drag files or folders onto the window.
   The programs are grouped by job: `123X456` → `B-601`, `B-A1`, `B-A2`, `F-601` …
   (b = boring/drill, f = fræs/mill, t = reg, A1/A2 = revisions).
2. Click a **program** to see its own hole list, exactly like the result sheet:

   | Tool | Dia (mm) | Count | Total hits | Text holes | Remarks |
   |------|---------:|------:|-----------:|-----------:|---------|
   | T03  | 0.800 | 170 + 1 | 171 | 153 | Text = 153 (123X04562601,*) |

   - **Count**: holes + tool-check holes, written as on the result sheet (`170 + 1`).
   - **Total hits**: every hit of the tool, the same as NC-CAM's *TOTAL HITS*.
   - **Text holes**: how many of the hits are the drilled job number (the sheet's *Int.nr.*).
   - **Remarks**: drilled text, stops (`8 / M06 / 1737`), depth (`M18Z0.56`), rout tools.
3. Click a **job** to see all its programs, followed by **JOB TOTAL BY HOLE SIZE**
   (every program added up per diameter).
   - *Newest revision only*: uses A2 before A1 before the original (on by default).
   - *Include milling programs*: adds the holes drilled by the F programs (on by default).
   - *View → Job view includes* turns drill / mill / registration / other programs on or off.
4. **Panel picture**: holes at their real size, small holes light blue, large holes dark blue.
   Click a row in the list to show that tool's holes in orange. Scroll to zoom, drag to move,
   double-click to fit, hover over a hole to see its tool and position, click a hole to find its row.
5. **Print list**, **Print picture** and **Export CSV** (opens in Excel) are in the toolbar and the File menu.
   Without a printer, choose **Microsoft Print to PDF** (built into Windows) to save the pages as a PDF.

## How the holes are counted

The program reads the Excellon code the same way the drilling machine does:

- Each X/Y position is one hit with the current tool (`T01`, `T0303` = tool 3 with compensation 3).
- **Step and repeat** (`M25` … `M01`, `M02X…Y…`, `M08`) is expanded: the pattern counts once,
  plus once for each `M02` offset. Offsets add up; `M70` swaps X/Y and `M80`/`M90` mirror the copy.
  A bare `M02` just before `M08` drills nothing.
- **Drilled text** (`M97,123X04562601,*`) is turned into holes with NC-CAM's 5 × 7 dot-matrix font
  and counted with the current tool. The next X/Y line is where the text starts, not a hole.
  The comma and `*` drill nothing.
- **Rout moves** (`G00`–`G03`, `M15` plunge, `M16`/`M17` retract) are milling, not holes.
  They are drawn as lines and their length is shown.
- The **tool-check hole** (the "+ 1") is the last hole of a tool, drilled in a column in the panel
  border (X ≈ 524–525, 5 mm apart). In milling programs it is the single hole after the step and repeat.

### Checked against the result sheets

All 58 numbers on the result sheets of four real jobs
(every tool, every check hole, every text count and every *Total-antal*) come out the same.
Run `build\HoleCounterCheck.exe ..\Jobs tests\expected.txt` to repeat the check.
The job files, result sheets and `expected.txt` belong to the customer and are not part of this repository;
the check needs a copy of them in a `Jobs` folder next to this one.

### Automatic checks on GitHub

Every upload is built and checked on a Windows runner (`.github\workflows\checks.yml`), using the
invented job in `tests\sample`. The expected numbers in `tests\sample-expected.txt` were worked out
by hand and cover step and repeat, turned and mirrored copies, drilled text, check holes, stops,
milling, inch programs, revisions and warnings. To run the same check on your own PC:

```
build\HoleCounterCheck.exe tests\sample tests\sample-expected.txt
```

## Things to know

- **The letter `A` in drilled text is a best guess.** Revision texts such as `123X04562601A1,*`
  contain an `A`, and no NC-CAM output we have shows one. The app gives a warning for these texts.
  If a result sheet for an A-revision disagrees, fix the font: *Help → Text font…* creates
  `TextFont.txt` next to the program; edit the `A` and press F5.
- Codes the customer's programs don't use (`G85` slots, `G82`–`G84` patterns, `M99` stored patterns)
  produce a **warning** in the Messages list rather than a silently wrong count.
- Files that are not NC programs (pictures, NC-CAM databases, plots) are skipped when a folder is opened.

## Building from source

Run `build.cmd`. It uses the C# compiler that is part of Windows
(`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`), so no Visual Studio is needed.

| Path | What it is |
|------|------------|
| `src\ExcellonParser.cs` | Reads a program, expands step and repeat and text, finds check holes |
| `src\TextFont.cs` | NC-CAM's drilled-text font |
| `src\Jobs.cs`, `src\Report.cs` | Job grouping, hole list, CSV and printing |
| `src\PanelView.cs`, `src\MainForm.cs` | Panel picture and main window |
| `tests\Check.cs` | `HoleCounterCheck.exe`, which compares the counts with a list of expected numbers |
| `tests\sample`, `tests\sample-expected.txt` | The invented job and its hand-worked numbers |
