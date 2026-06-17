# SAM — Pallet Car Design Automation

A WPF desktop application (.NET 8, Windows) that automates parametric pallet car design by driving **SolidWorks 2026** through its COM API.

## What it does

1. Enter pallet car dimensions (length, width, thickness, pin, wheel, lug, rib parameters).
2. Click **GENERATE** — SAM copies the SolidWorks assembly/drawing templates, updates all global variables, forces a rebuild, and saves the result to a named project folder.
3. Export the result as a **SolidWorks Drawing**, **PDF**, or **STEP** file with one click.

## Requirements

| Requirement | Version |
|---|---|
| Windows | 10 / 11 (64-bit) |
| .NET | 8.0 (Windows) |
| SolidWorks | 2026 (3DEXPERIENCE R2026x) |

SolidWorks must be installed at the default path:
```
C:\Program Files\Dassault Systemes\SOLIDWORKS 3DEXPERIENCE R2026x\SOLIDWORKS\
```

## Template setup

Place the following files in a `Templates\` folder next to the executable before running:

```
Templates\
  PalletTemplate.SLDASM   ← SolidWorks assembly template
  PalletTemplate.SLDDRW   ← SolidWorks drawing template
```

The status bar at the bottom of the app shows **Template: Ready** when both files are found.

## Build

Open `WpfApp4.sln` in Visual Studio 2022 and build in **Debug** or **Release** configuration (x64).

## Usage

1. Launch `WpfApp4.exe`.
2. Enter a **Project Name** and choose an **Output Folder**.
3. Fill in all dimension fields (all values in mm).
4. Select whether a **Wear Plate** is required.
5. Click **GENERATE**. SolidWorks will open, update, and save the model automatically.
6. Use the **DRAWING / PDF / STEP** buttons to export.

## Project structure

```
WpfApp4/
├── App.xaml / App.xaml.cs       — application entry point
├── MainWindow.xaml               — UI layout
├── MainWindow.xaml.cs            — business logic & SolidWorks API calls
├── WpfApp4.csproj                — project file (.NET 8, WPF)
├── Templates/                    — place SLDASM + SLDDRW templates here
└── *.png                         — logo and preview images
```

## Developed by

[BVM Engineering College](https://www.bvmengineering.ac.in) · DM Lab  
For **Rhino Machines Pvt. Ltd.**
