
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;                          // OpenFolderDialog
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SAM
{
    public partial class MainWindow : Window
    {
        // ── Template paths — fixed, relative to executable ───────────────
        private static readonly string AssemblyTemplatePath =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Templates", "PalletTemplate.SLDASM");
        private static readonly string DrawingTemplatePath =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Templates", "PalletTemplate.SLDDRW");

        // ── Cached SolidWorks instance ────────────────────────────────────
        private SldWorks? _swApp;

        // ── Generated file paths ──────────────────────────────────────────
        private string _generatedAssemblyPath = string.Empty;
        private string _generatedDrawingPath = string.Empty;

        // ── Input tab order (Enter key advances through this sequence) ────
        private List<TextBox> _tabOrder = null!;

        // ─────────────────────────────────────────────────────────────────
        public MainWindow()
        {
            InitializeComponent();
            VerifyTemplates();

            _tabOrder = new List<TextBox>
            {
                txtProjectName,
                txtPCLength, txtPCWidth, txtPCThickness,
                txtRibPitchL, txtRibPitchW,
                txtPinDiameter, txtPinHoleCenter,
                txtWheelCenter, txtWheelFF, txtWheelCenterHeight,
                txtLugThickness, txtLugHeight
            };

            foreach (TextBox tb in _tabOrder)
            {
                tb.KeyDown += InputBox_KeyDown;
                tb.PreviewKeyDown += InputBox_PreviewKeyDown;
            }
        }

        // ══════════════════════════════════════════════════════════════════
        //  ENTER KEY NAVIGATION
        // ══════════════════════════════════════════════════════════════════

        private void InputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;

            int idx = _tabOrder.IndexOf((TextBox)sender);
            if (idx >= 0 && idx < _tabOrder.Count - 1)
                _tabOrder[idx + 1].Focus();
            else
                Generate_Click(sender, new RoutedEventArgs());
        }

        private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Back) return;

            var tb = (TextBox)sender;
            if (tb.Text.Length > 0) return; // let TextBox handle normal delete

            e.Handled = true;
            int idx = _tabOrder.IndexOf(tb);
            if (idx > 0)
                _tabOrder[idx - 1].Focus();
        }

        // ══════════════════════════════════════════════════════════════════
        //  STARTUP CHECKS
        // ══════════════════════════════════════════════════════════════════

        private void VerifyTemplates()
        {
            bool ok = File.Exists(AssemblyTemplatePath) && File.Exists(DrawingTemplatePath);

            dotTemplate.Fill = ok
                ? new System.Windows.Media.SolidColorBrush(
                      System.Windows.Media.Color.FromRgb(16, 185, 129))
                : new System.Windows.Media.SolidColorBrush(
                      System.Windows.Media.Color.FromRgb(239, 68, 68));

            lblTemplateStatus.Text = ok
                ? "Template: Ready"
                : "Template: Missing — check Templates folder";
        }

        // ══════════════════════════════════════════════════════════════════
        //  BROWSE FOLDER
        //  FIX: uses Microsoft.Win32.OpenFolderDialog (.NET 8 WPF built-in)
        //       instead of System.Windows.Forms.FolderBrowserDialog
        // ══════════════════════════════════════════════════════════════════

        private void BrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            OpenFolderDialog dlg = new()
            {
                Title = "Select output folder for generated project",
                Multiselect = false
            };

            if (dlg.ShowDialog() == true)
                txtOutputFolder.Text = dlg.FolderName;
        }


        // ══════════════════════════════════════════════════════════════════
        //  GENERATE — main workflow
        // ══════════════════════════════════════════════════════════════════

        private void Generate_Click(object sender, RoutedEventArgs e)
        {
            if (!ValidateInputs(
                    out string projectName,
                    out string outputFolder,
                    out double pcLength,
                    out double pcWidth,
                    out double pcThickness,
                    out double pinDiameter,
                    out double pinHoleCenter,
                    out double wheelCenter,
                    out double wheelFF,
                    out double wheelCenterHeight,
                    out double lugThickness,
                    out double lugHeight,
                    out double ribPitchL,
                    out double ribPitchW,
                    out double wearPlate,
                    out double wheelType))
                return;

            if (!File.Exists(AssemblyTemplatePath) || !File.Exists(DrawingTemplatePath))
            {
                ShowError("Template files not found.\n\n"
                        + $"Expected:\n{AssemblyTemplatePath}\n{DrawingTemplatePath}");
                return;
            }

            SetActivity($"Creating project folder: {projectName}");

            try
            {
                // 3. Create project folder
                string projectFolder = Path.Combine(outputFolder, projectName);

                bool isRegenerate = string.Equals(
                    _generatedAssemblyPath,
                    Path.Combine(projectFolder, $"{projectName}.SLDASM"),
                    StringComparison.OrdinalIgnoreCase);

                if (Directory.Exists(projectFolder) && !isRegenerate)
                {
                    MessageBoxResult confirm = MessageBox.Show(
                        $"Folder already exists:\n{projectFolder}\n\nOverwrite?",
                        "SAM", MessageBoxButton.YesNo, MessageBoxImage.Warning);

                    if (confirm != MessageBoxResult.Yes) return;
                }

                Directory.CreateDirectory(projectFolder);

                // 4. Close any previously opened generated documents, then copy templates
                string newAssemblyPath = Path.Combine(projectFolder, $"{projectName}.SLDASM");
                string newDrawingPath  = Path.Combine(projectFolder, $"{projectName}.SLDDRW");

                CloseGeneratedDocuments(newAssemblyPath, newDrawingPath);

                SetActivity("Copying template files…");
                File.Copy(AssemblyTemplatePath, newAssemblyPath, overwrite: true);
                File.Copy(DrawingTemplatePath,  newDrawingPath,  overwrite: true);

                _generatedAssemblyPath = newAssemblyPath;
                _generatedDrawingPath  = newDrawingPath;

                // 5. Connect to SolidWorks
                SetActivity("Connecting to SolidWorks 2026…");
                _swApp = ConnectToSolidWorks();

                if (_swApp == null)
                {
                    ShowError("Could not connect to SolidWorks.\n"
                            + "Please open SolidWorks 2026 and try again.");
                    return;
                }

                UpdateSWStatus(connected: true);

                // 6. Open the copied assembly
                SetActivity("Opening assembly…");
                int errors = 0, warnings = 0;

                ModelDoc2 swModel = (ModelDoc2)_swApp.OpenDoc6(
                    _generatedAssemblyPath,
                    (int)swDocumentTypes_e.swDocASSEMBLY,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    "", ref errors, ref warnings);

                if (swModel == null)
                {
                    ShowError($"Failed to open assembly.\nSolidWorks error code: {errors}");
                    return;
                }

                // 7. Update all global variables
                SetActivity("Updating global variables…");

                UpdateGlobalVariable(swModel, "PC Length", pcLength);
                UpdateGlobalVariable(swModel, "PC Width", pcWidth);
                UpdateGlobalVariable(swModel, "PC Thickness", pcThickness);
                UpdateGlobalVariable(swModel, "Pin Diameter", pinDiameter);
                UpdateGlobalVariable(swModel, "Pin Hole Center", pinHoleCenter);
                UpdateGlobalVariable(swModel, "Wheel Center", wheelCenter);
                UpdateGlobalVariable(swModel, "Wheel F/F", wheelFF);
                UpdateGlobalVariable(swModel, "Wheel Center Height From Top", wheelCenterHeight);
                UpdateGlobalVariable(swModel, "Lifting Lug Thickness", lugThickness);
                UpdateGlobalVariable(swModel, "Lifting Lug Height", lugHeight);
                UpdateGlobalVariable(swModel, "Rib Pitch L", ribPitchL);
                UpdateGlobalVariable(swModel, "Rib Pitch W", ribPitchW);
                UpdateGlobalVariable(swModel, "Wear Plate", wearPlate);
                UpdateGlobalVariable(swModel, "Wheel Type", wheelType);

                // 8. Evaluate equations then rebuild all components + assembly
                SetActivity("Rebuilding model…");
                RebuildAssemblyFully(swModel);

                // 9. Save assembly
                SetActivity("Saving assembly…");
                swModel.Save3(
                    (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                    ref errors, ref warnings);

                // 10. Open drawing, rebuild, save — ensures drawing reflects updated assembly
                SetActivity("Updating drawing…");
                ModelDoc2 swDrawing = (ModelDoc2)_swApp.OpenDoc6(
                    _generatedDrawingPath,
                    (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    "", ref errors, ref warnings);

                if (swDrawing != null)
                {
                    swDrawing.ForceRebuild3(true);
                    swDrawing.Save3(
                        (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                        ref errors, ref warnings);
                }

                // 11. Write log
                WriteLog(projectFolder, projectName,
                         pcLength, pcWidth, pcThickness,
                         pinDiameter, pinHoleCenter,
                         wheelCenter, wheelFF, wheelCenterHeight,
                         lugThickness, lugHeight,
                         ribPitchL, ribPitchW,
                         wearPlate == 1 ? "Required" : "Not Required");

                SetActivity($"✔  {projectName} generated successfully");

                MessageBox.Show(
                    $"Project generated successfully!\n\nLocation:\n{projectFolder}",
                    "SAM — Generation Complete",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ShowError($"Generation failed:\n\n{ex.Message}");
                SetActivity("Generation failed — see error message");
            }
        }

        // ══════════════════════════════════════════════════════════════════
        //  SOLIDWORKS CONNECTION
        //  FIX: Marshal.GetActiveObject is not available in .NET 8 Core.
        //       Replaced with Marshal.BindToMoniker which IS available and
        //       attaches to a running SolidWorks instance via COM ROT.
        // ══════════════════════════════════════════════════════════════════

        private static SldWorks? ConnectToSolidWorks()
        {
            // ── Try attaching to a running instance via ProgID ────────────
            try
            {
                // BindToMoniker resolves a running COM server from the ROT
                // "SldWorks.Application.34" = SW 2026 (version number 34)
                object comObj = Marshal.BindToMoniker("!SldWorks.Application.34");
                if (comObj is SldWorks existingApp)
                    return existingApp;
            }
            catch
            {
                // No running instance — fall through to launch
            }

            // ── Launch a new SolidWorks instance ──────────────────────────
            try
            {
                Type? swType = Type.GetTypeFromProgID("SldWorks.Application.34");
                if (swType == null) return null;

                SldWorks newApp = (SldWorks)Activator.CreateInstance(swType)!;
                newApp.Visible = true;
                return newApp;
            }
            catch
            {
                return null;
            }
        }

        // ══════════════════════════════════════════════════════════════════
        //  CLOSE PREVIOUSLY GENERATED DOCUMENTS
        //  Must close drawing before assembly (drawing references assembly).
        //  Swallows all exceptions — if SW already closed them, that's fine.
        // ══════════════════════════════════════════════════════════════════

        private void CloseGeneratedDocuments(string newAssemblyPath, string newDrawingPath)
        {
            if (_swApp == null) return;

            // Paths to close: the previously generated files AND the new target
            // paths (in case a prior run left them open under the same name).
            var toClose = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                _generatedDrawingPath,   // old drawing (close before old assembly)
                newDrawingPath,          // new target drawing
                _generatedAssemblyPath,  // old assembly
                newAssemblyPath          // new target assembly
            };
            toClose.Remove(string.Empty);

            // Close drawings first, then assemblies
            foreach (string path in toClose)
            {
                if (!path.EndsWith(".SLDDRW", StringComparison.OrdinalIgnoreCase)) continue;
                try { _swApp.CloseDoc(path); } catch { }
            }
            foreach (string path in toClose)
            {
                if (!path.EndsWith(".SLDASM", StringComparison.OrdinalIgnoreCase)) continue;
                try { _swApp.CloseDoc(path); } catch { }
            }
        }

        // ══════════════════════════════════════════════════════════════════
        //  FULL ASSEMBLY REBUILD
        //  Correct order: evaluate equations → rebuild each part component
        //  → rebuild assembly (all configs). This matches Ctrl+Q behaviour.
        // ══════════════════════════════════════════════════════════════════

        private static void RebuildAssemblyFully(ModelDoc2 swModel)
        {
            // 1. Force the equation manager to evaluate all equations first
            EquationMgr eqMgr = (EquationMgr)swModel.GetEquationMgr();
            eqMgr.EvaluateAll();

            // 2. Rebuild every component (part/sub-assembly) inside the assembly
            AssemblyDoc swAsm = (AssemblyDoc)swModel;
            object[] components = (object[])swAsm.GetComponents(false); // false = top-level only
            if (components != null)
            {
                foreach (object compObj in components)
                {
                    Component2 comp = (Component2)compObj;
                    ModelDoc2? compModel = (ModelDoc2?)comp.GetModelDoc2();
                    compModel?.ForceRebuild3(true);
                }
            }

            // 3. Rebuild the assembly itself across all configurations
            swModel.ForceRebuild3(true);
        }

        // ══════════════════════════════════════════════════════════════════
        //  UPDATE GLOBAL VARIABLE
        // ══════════════════════════════════════════════════════════════════

        private static void UpdateGlobalVariable(
            ModelDoc2 swModel,
            string variableName,
            double value)
        {
            EquationMgr eqMgr = (EquationMgr)swModel.GetEquationMgr();
            int count = eqMgr.GetCount();

            // Wear Plate and Wheel Type are unitless flags (0 or 1) — no "mm" suffix
            bool isFlag = variableName.Equals("Wear Plate", StringComparison.OrdinalIgnoreCase)
                       || variableName.Equals("Wheel Type", StringComparison.OrdinalIgnoreCase);

            // Use invariant culture so decimals always use "." not ","
            string valueStr = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string newEquation = isFlag
                ? $"\"{variableName}\" = {(int)value}"
                : $"\"{variableName}\" = {valueStr}mm";

            for (int i = 0; i < count; i++)
            {
                string eq = eqMgr.Equation[i] ?? string.Empty;

                if (eq.StartsWith($"\"{variableName}\"",
                        StringComparison.OrdinalIgnoreCase))
                {
                    // Delete and re-add: more reliable than direct assignment,
                    // ensures SolidWorks marks the equation as dirty for rebuild.
                    eqMgr.Delete(i);
                    eqMgr.Add2(i, newEquation, false); // false = don't solve yet; batch solve later
                    return;
                }
            }

            // Variable not found — add it
            eqMgr.Add2(-1, newEquation, false);
        }

        // ══════════════════════════════════════════════════════════════════
        //  EXPORT — DRAWING
        // ══════════════════════════════════════════════════════════════════

        private void ExportDrawing_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureGenerated()) return;
            OpenFileInSolidWorks(_generatedDrawingPath);
        }

        // ══════════════════════════════════════════════════════════════════
        //  EXPORT — PDF
        // ══════════════════════════════════════════════════════════════════

        private void ExportPDF_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureGenerated()) return;

            try
            {
                SetActivity("Exporting PDF…");
                string pdfPath = Path.ChangeExtension(_generatedDrawingPath, ".pdf");
                ExportToPDF(_generatedDrawingPath, pdfPath);
                SetActivity($"✔  PDF saved: {Path.GetFileName(pdfPath)}");
                MessageBox.Show($"PDF exported:\n{pdfPath}", "SAM",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void ExportToPDF(string drawingPath, string pdfPath)
        {
            _swApp ??= ConnectToSolidWorks()
                       ?? throw new InvalidOperationException("SolidWorks is not connected.");

            int errors = 0, warnings = 0;
            ModelDoc2 drw = (ModelDoc2)_swApp.OpenDoc6(
                drawingPath,
                (int)swDocumentTypes_e.swDocDRAWING,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                "", ref errors, ref warnings);

            if (drw == null)
                throw new InvalidOperationException($"Could not open drawing. Error: {errors}");

            ExportPdfData pdfData = (ExportPdfData)_swApp.GetExportFileData(
                (int)swExportDataFileType_e.swExportPdfData);

            pdfData.SetSheets(
                (int)swExportDataSheetsToExport_e.swExportData_ExportAllSheets, 0);

            bool ok = drw.Extension.SaveAs(
                pdfPath,
                (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                pdfData, ref errors, ref warnings);

            if (!ok)
                throw new InvalidOperationException($"PDF export failed. Error: {errors}");
        }

        // ══════════════════════════════════════════════════════════════════
        //  EXPORT — STEP
        // ══════════════════════════════════════════════════════════════════

        private void ExportSTEP_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureGenerated()) return;

            try
            {
                SetActivity("Exporting STEP…");
                string stepPath = Path.ChangeExtension(_generatedAssemblyPath, ".step");
                ExportToSTEP(_generatedAssemblyPath, stepPath);
                SetActivity($"✔  STEP saved: {Path.GetFileName(stepPath)}");
                MessageBox.Show($"STEP exported:\n{stepPath}", "SAM",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void ExportToSTEP(string assemblyPath, string stepPath)
        {
            _swApp ??= ConnectToSolidWorks()
                       ?? throw new InvalidOperationException("SolidWorks is not connected.");

            int errors = 0, warnings = 0;
            ModelDoc2 asm = (ModelDoc2)_swApp.OpenDoc6(
                assemblyPath,
                (int)swDocumentTypes_e.swDocASSEMBLY,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                "", ref errors, ref warnings);

            if (asm == null)
                throw new InvalidOperationException($"Could not open assembly. Error: {errors}");

            bool ok = asm.Extension.SaveAs(
                stepPath,
                (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                null, ref errors, ref warnings);

            if (!ok)
                throw new InvalidOperationException($"STEP export failed. Error: {errors}");
        }

        // ══════════════════════════════════════════════════════════════════
        //  EXPORT — BOM
        //  FIX: Removed GetBomManager / BomManager / swBomStructure_e
        //       (those don't exist in the SolidWorks interop DLLs).
        //       Uses Feature scan + BomTableAnnotation — works on all SW versions.
        // ══════════════════════════════════════════════════════════════════




        // ══════════════════════════════════════════════════════════════════
        //  OPEN FILE IN SOLIDWORKS
        // ══════════════════════════════════════════════════════════════════

        private void OpenFileInSolidWorks(string filePath)
        {
            try
            {
                _swApp ??= ConnectToSolidWorks();
                if (_swApp == null) { ShowError("SolidWorks not connected."); return; }

                int errors = 0, warnings = 0;
                bool isDrawing = filePath.EndsWith(".SLDDRW",
                                     StringComparison.OrdinalIgnoreCase);

                _swApp.OpenDoc6(
                    filePath,
                    isDrawing
                        ? (int)swDocumentTypes_e.swDocDRAWING
                        : (int)swDocumentTypes_e.swDocASSEMBLY,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    "", ref errors, ref warnings);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        // ══════════════════════════════════════════════════════════════════
        //  RESET
        // ══════════════════════════════════════════════════════════════════

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            txtProjectName.Clear();
            txtOutputFolder.Clear();
            txtPCLength.Clear();
            txtPCWidth.Clear();
            txtPCThickness.Clear();
            txtPinDiameter.Clear();
            txtPinHoleCenter.Clear();
            txtWheelCenter.Clear();
            txtWheelFF.Clear();
            txtWheelCenterHeight.Clear();
            txtLugThickness.Clear();
            txtLugHeight.Clear();
            txtRibPitchL.Clear();
            txtRibPitchW.Clear();
            cmbWearPlate.SelectedIndex = 0;
            cmbWheelType.SelectedIndex = 0;

            _generatedAssemblyPath = string.Empty;
            _generatedDrawingPath = string.Empty;

            SetActivity("Reset — ready for new project");
        }

        // ══════════════════════════════════════════════════════════════════
        //  VALIDATION
        //  FIX: Separated string/double default assignments so types match.
        //       Original code had projectName (string) assigned alongside
        //       doubles on one line — that caused "cannot convert double to string".
        // ══════════════════════════════════════════════════════════════════

        private bool ValidateInputs(
            out string projectName,
            out string outputFolder,
            out double pcLength,
            out double pcWidth,
            out double pcThickness,
            out double pinDiameter,
            out double pinHoleCenter,
            out double wheelCenter,
            out double wheelFF,
            out double wheelCenterHeight,
            out double lugThickness,
            out double lugHeight,
            out double ribPitchL,
            out double ribPitchW,
            out double wearPlate,
            out double wheelType)
        {
            // ── Initialize all outs to their defaults ─────────────────────
            projectName = string.Empty;   // string — separate from the doubles below
            outputFolder = string.Empty;
            pcLength = 0;
            pcWidth = 0;
            pcThickness = 0;
            pinDiameter = 0;
            pinHoleCenter = 0;
            wheelCenter = 0;
            wheelFF = 0;
            wheelCenterHeight = 0;
            lugThickness = 0;
            lugHeight = 0;
            ribPitchL = 0;
            ribPitchW = 0;
            wearPlate = 0;
            wheelType = 0;

            // ── Project name ──────────────────────────────────────────────
            projectName = txtProjectName.Text.Trim();
            if (string.IsNullOrWhiteSpace(projectName))
            { ShowError("Enter a Project Name."); return false; }

            char[] invalidChars = Path.GetInvalidFileNameChars();
            foreach (char c in projectName)
            {
                if (Array.IndexOf(invalidChars, c) >= 0)
                { ShowError($"Project Name contains invalid character: '{c}'"); return false; }
            }

            // ── Output folder ─────────────────────────────────────────────
            outputFolder = txtOutputFolder.Text.Trim();
            if (string.IsNullOrWhiteSpace(outputFolder))
            { ShowError("Select an Output Folder."); return false; }

            // ── Numeric fields ────────────────────────────────────────────
            if (!ParseField(txtPCLength, "Pallet Car Length", out pcLength)) return false;
            if (!ParseField(txtPCWidth, "Pallet Car Width", out pcWidth)) return false;
            if (!ParseField(txtPCThickness, "Pallet Car Thickness", out pcThickness)) return false;
            if (!ParseField(txtPinDiameter, "Pin Diameter", out pinDiameter)) return false;
            if (!ParseField(txtPinHoleCenter, "Pin Hole Centre Distance", out pinHoleCenter)) return false;
            if (!ParseField(txtWheelCenter, "Wheel Centre", out wheelCenter)) return false;
            if (!ParseField(txtWheelFF, "Wheel F/F", out wheelFF)) return false;
            if (!ParseField(txtWheelCenterHeight, "Wheel Centre Height From Top", out wheelCenterHeight)) return false;
            if (!ParseField(txtLugThickness, "Lifting Lug Thickness", out lugThickness)) return false;
            if (!ParseField(txtLugHeight, "Lifting Lug Height", out lugHeight)) return false;
            if (!ParseField(txtRibPitchL, "Rib Pitch L", out ribPitchL)) return false;
            if (!ParseField(txtRibPitchW, "Rib Pitch W", out ribPitchW)) return false;

            wearPlate = cmbWearPlate.SelectedIndex == 0 ? 1 : 0;
            wheelType = cmbWheelType.SelectedIndex;   // 40 LBS = 0, 60 LBS = 1
            return true;
        }

        private static bool ParseField(TextBox tb, string fieldName, out double value)
        {
            if (double.TryParse(tb.Text.Trim(),
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out value) && value > 0)
                return true;

            MessageBox.Show(
                $"Invalid value for '{fieldName}'.\nEnter a positive number (mm).",
                "SAM — Input Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            tb.Focus();
            return false;
        }

        // ══════════════════════════════════════════════════════════════════
        //  LOG FILE
        // ══════════════════════════════════════════════════════════════════

        private static void WriteLog(
            string folder, string projectName,
            double l, double w, double t,
            double pinD, double pinH,
            double wc, double wff, double wch,
            double lt, double lh,
            double rpl, double rpw,
            string wearPlate)
        {
            string logPath = Path.Combine(folder, "GenerationLog.txt");

            var sb = new StringBuilder();
            sb.AppendLine("═══════════════════════════════════════");
            sb.AppendLine("  SAM — Pallet Car Design Automation");
            sb.AppendLine("  Rhino Machines Pvt. Ltd.");
            sb.AppendLine("═══════════════════════════════════════");
            sb.AppendLine($"  Project     : {projectName}");
            sb.AppendLine($"  Generated   : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine("───────────────────────────────────────");
            sb.AppendLine("  GENERAL PARAMETERS");
            sb.AppendLine($"  PC Length              : {l} mm");
            sb.AppendLine($"  PC Width               : {w} mm");
            sb.AppendLine($"  PC Thickness           : {t} mm");
            sb.AppendLine("───────────────────────────────────────");
            sb.AppendLine("  PIN PARAMETERS");
            sb.AppendLine($"  Pin Diameter           : {pinD} mm");
            sb.AppendLine($"  Pin Hole Centre Dist   : {pinH} mm");
            sb.AppendLine("───────────────────────────────────────");
            sb.AppendLine("  WHEEL PARAMETERS");
            sb.AppendLine($"  Wheel Centre           : {wc} mm");
            sb.AppendLine($"  Wheel F/F              : {wff} mm");
            sb.AppendLine($"  Wheel Centre Height    : {wch} mm");
            sb.AppendLine("───────────────────────────────────────");
            sb.AppendLine("  LIFTING LUG");
            sb.AppendLine($"  Lug Thickness          : {lt} mm");
            sb.AppendLine($"  Lug Height             : {lh} mm");
            sb.AppendLine("───────────────────────────────────────");
            sb.AppendLine("  STRUCTURAL");
            sb.AppendLine($"  Rib Pitch L            : {rpl} mm");
            sb.AppendLine($"  Rib Pitch W            : {rpw} mm");
            sb.AppendLine("───────────────────────────────────────");
            sb.AppendLine("  OPTIONAL");
            sb.AppendLine($"  Wear Plate             : {wearPlate}");
            sb.AppendLine("═══════════════════════════════════════");

            File.WriteAllText(logPath, sb.ToString(), Encoding.UTF8);
        }

        // ══════════════════════════════════════════════════════════════════
        //  UI HELPERS
        // ══════════════════════════════════════════════════════════════════

        private bool EnsureGenerated()
        {
            if (!string.IsNullOrEmpty(_generatedAssemblyPath)) return true;
            ShowError("No project has been generated yet.\nClick GENERATE first.");
            return false;
        }

        private void UpdateSWStatus(bool connected)
        {
            var green = new System.Windows.Media.SolidColorBrush(
                            System.Windows.Media.Color.FromRgb(16, 185, 129));
            var red = new System.Windows.Media.SolidColorBrush(
                            System.Windows.Media.Color.FromRgb(239, 68, 68));

            dotSW.Fill = connected ? green : red;
            lblSWStatus.Text = connected ? "SolidWorks: Connected" : "SolidWorks: Disconnected";
        }

        private void SetActivity(string message) =>
            lblActivity.Text = message;

        private static void ShowError(string message) =>
            MessageBox.Show(message, "SAM — Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
    }
}