using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using InventorFlow.Contracts;
using InventorFlow.Core;
using InventorFlow.Executors;
using Newtonsoft.Json;
using WinForms = System.Windows.Forms;
using Wpf = System.Windows;

namespace InventorFlow.AddIn.UI
{
    public partial class MainControl : Wpf.Controls.UserControl
    {
        private readonly InventorSessionHost _sessionHost;
        private readonly ObservableCollection<ScenarioListRow> _displayedRows = new ObservableCollection<ScenarioListRow>();
        private readonly ObservableCollection<LogRow> _logRows = new ObservableCollection<LogRow>();
        private readonly List<string> _orderedIds = new List<string>();
        private readonly HashSet<string> _checkedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private string _editingScenarioId;
        private BatchRunReport _lastReport;
        private CancellationTokenSource _runCts;

        public MainControl(InventorSessionHost sessionHost)
        {
            InitializeComponent();
            _sessionHost = sessionHost ?? throw new ArgumentNullException(nameof(sessionHost));

            ScenariosDataGrid.ItemsSource = _displayedRows;
            LogsDataGrid.ItemsSource = _logRows;

            InitializeFilterCombos();
            InitializeEditorForm();
            LoadScenariosFromDisk();
        }

        private void InitializeFilterCombos()
        {
            RepoPathTextBox.Text = _sessionHost.Repository.RootDirectory;

            DocTypeFilterCombo.ItemsSource = new[]
            {
                new FilterOption<DocumentKind?>("Tất cả tệp", null),
                new FilterOption<DocumentKind?>("Chi tiết (.ipt)", DocumentKind.Part),
                new FilterOption<DocumentKind?>("Cụm lắp ráp (.iam)", DocumentKind.Assembly),
                new FilterOption<DocumentKind?>("Bản vẽ (.idw/.dwg)", DocumentKind.Drawing),
                new FilterOption<DocumentKind?>("Phân rã (.ipn)", DocumentKind.Presentation)
            };
            DocTypeFilterCombo.DisplayMemberPath = "Label";
            DocTypeFilterCombo.SelectedIndex = 0;

            EngineFilterCombo.ItemsSource = new[]
            {
                new FilterOption<ScenarioEngineType?>("Tất cả loại", null),
                new FilterOption<ScenarioEngineType?>("Quy trình JSON", ScenarioEngineType.JsonWorkflow),
                new FilterOption<ScenarioEngineType?>("Quy tắc iLogic", ScenarioEngineType.ILogic),
                new FilterOption<ScenarioEngineType?>("Mã nguồn C#", ScenarioEngineType.CSharpScript),
                new FilterOption<ScenarioEngineType?>("Tiện ích .DLL", ScenarioEngineType.DllPlugin),
                new FilterOption<ScenarioEngineType?>("Tập lệnh ngoài", ScenarioEngineType.ExternalProcess)
            };
            EngineFilterCombo.DisplayMemberPath = "Label";
            EngineFilterCombo.SelectedIndex = 0;

            ExecutionScopeCombo.ItemsSource = new[]
            {
                new FilterOption<ExecutionScope>("Tài liệu đang mở", ExecutionScope.ActiveDocument),
                new FilterOption<ExecutionScope>("Tất cả tài liệu đang mở", ExecutionScope.AllOpenDocuments),
                new FilterOption<ExecutionScope>("Hàng loạt trong thư mục", ExecutionScope.BatchFolder),
                new FilterOption<ExecutionScope>("Toàn bộ cụm lắp ráp & chi tiết con (.iam)", ExecutionScope.AssemblyChildren)
            };
            ExecutionScopeCombo.DisplayMemberPath = "Label";
            ExecutionScopeCombo.SelectedIndex = 0;

            EditEngineCombo.ItemsSource = new[]
            {
                new FilterOption<ScenarioEngineType>(VietnameseDisplayNames.FormatEngine(ScenarioEngineType.JsonWorkflow), ScenarioEngineType.JsonWorkflow),
                new FilterOption<ScenarioEngineType>(VietnameseDisplayNames.FormatEngine(ScenarioEngineType.ILogic), ScenarioEngineType.ILogic),
                new FilterOption<ScenarioEngineType>(VietnameseDisplayNames.FormatEngine(ScenarioEngineType.CSharpScript), ScenarioEngineType.CSharpScript),
                new FilterOption<ScenarioEngineType>(VietnameseDisplayNames.FormatEngine(ScenarioEngineType.ExternalProcess), ScenarioEngineType.ExternalProcess)
            };
            EditEngineCombo.DisplayMemberPath = "Label";
            EditEngineCombo.SelectedValuePath = "Value";
            EditEngineCombo.SelectedValue = ScenarioEngineType.JsonWorkflow;
        }

        private void InitializeEditorForm()
        {
            _editingScenarioId = null;
            EditNameTextBox.Text = string.Empty;
            EditCategoryTextBox.Text = "Chung";
            EditTagsTextBox.Text = string.Empty;
            EditDescriptionTextBox.Text = string.Empty;
            EditVariablesTextBox.Text = "outputDir={FileDir}\\Release";
            EditEngineCombo.IsEnabled = true;
            EditEngineCombo.SelectedValue = ScenarioEngineType.JsonWorkflow;
            ChkDocAny.IsChecked = true;
            ChkDocPart.IsChecked = false;
            ChkDocAssembly.IsChecked = false;
            ChkDocDrawing.IsChecked = false;
            ChkDocPresentation.IsChecked = false;
            ChkStopOnError.IsChecked = true;
            EditContentTextBox.IsReadOnly = false;
            EditContentTextBox.Text = BuildDefaultJsonTemplate();
            EditorModeStatusText.Text = "Chế độ: Tạo mới";
        }

        private void LoadScenariosFromDisk()
        {
            IList<ScenarioRecord> all = _sessionHost.Repository.GetAll();
            HashSet<string> validIds = new HashSet<string>(all.Select(r => r.Metadata.Id), StringComparer.OrdinalIgnoreCase);

            // Keep existing custom ordering where possible, append new scenarios at the end.
            _orderedIds.RemoveAll(id => !validIds.Contains(id));
            for (int i = 0; i < all.Count; i++)
            {
                string id = all[i].Metadata.Id;
                if (!_orderedIds.Contains(id))
                {
                    _orderedIds.Add(id);
                }
            }

            ApplyFilters();
        }

        private void ApplyFilters()
        {
            string query = SearchTextBox.Text ?? string.Empty;
            FilterOption<DocumentKind?> docFilter = DocTypeFilterCombo.SelectedItem as FilterOption<DocumentKind?>;
            FilterOption<ScenarioEngineType?> engFilter = EngineFilterCombo.SelectedItem as FilterOption<ScenarioEngineType?>;

            IList<ScenarioRecord> matched = _sessionHost.Repository.Search(
                query,
                docFilter != null ? docFilter.Value : null,
                engFilter != null ? engFilter.Value : null,
                null);

            Dictionary<string, ScenarioRecord> byId = matched.ToDictionary(r => r.Metadata.Id, StringComparer.OrdinalIgnoreCase);

            _displayedRows.Clear();
            for (int i = 0; i < _orderedIds.Count; i++)
            {
                ScenarioRecord rec;
                if (!byId.TryGetValue(_orderedIds[i], out rec))
                {
                    continue;
                }

                ScenarioListRow row = new ScenarioListRow(rec, _checkedIds.Contains(rec.Metadata.Id));
                row.PropertyChanged += OnRowSelectionPropertyChanged;
                _displayedRows.Add(row);
            }
        }

        private void OnRowSelectionPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "IsSelected")
            {
                ScenarioListRow row = sender as ScenarioListRow;
                if (row != null)
                {
                    if (row.IsSelected)
                    {
                        _checkedIds.Add(row.Id);
                    }
                    else
                    {
                        _checkedIds.Remove(row.Id);
                    }
                }
            }
        }

        private void OnBrowseRepoClick(object sender, Wpf.RoutedEventArgs e)
        {
            using (WinForms.FolderBrowserDialog dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "Chọn thư mục lưu kho kịch bản InventorFlow";
                dlg.SelectedPath = _sessionHost.Repository.RootDirectory;
                if (dlg.ShowDialog() == WinForms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    _sessionHost.Repository.SetRootDirectory(dlg.SelectedPath);
                    RepoPathTextBox.Text = _sessionHost.Repository.RootDirectory;
                    _orderedIds.Clear();
                    _checkedIds.Clear();
                    LoadScenariosFromDisk();
                }
            }
        }

        private void OnOpenRepoFolderClick(object sender, Wpf.RoutedEventArgs e)
        {
            try
            {
                Process.Start("explorer.exe", _sessionHost.Repository.RootDirectory);
            }
            catch (Exception ex)
            {
                ShowError("Không thể mở thư mục: " + ex.Message);
            }
        }

        private void OnRefreshClick(object sender, Wpf.RoutedEventArgs e)
        {
            LoadScenariosFromDisk();
        }

        private void OnImportFilesClick(object sender, Wpf.RoutedEventArgs e)
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Chọn tệp kịch bản để nhập",
                Multiselect = true,
                Filter = "Tất cả tệp kịch bản|*.json;*.iLogicVb;*.vb;*.txt;*.cs;*.csx;*.dll;*.ps1;*.bat;*.cmd;*.py;*.zip|"
                       + "Quy trình JSON (*.json)|*.json|"
                       + "Quy tắc iLogic (*.iLogicVb;*.vb)|*.iLogicVb;*.vb;*.txt|"
                       + "Mã nguồn C# (*.cs;*.csx)|*.cs;*.csx|"
                       + "Tiện ích đã biên dịch (*.dll)|*.dll|"
                       + "Gói nén ZIP (*.zip)|*.zip|"
                       + "Tất cả tệp (*.*)|*.*"
            };

            if (dlg.ShowDialog() != true || dlg.FileNames == null || dlg.FileNames.Length == 0)
            {
                return;
            }

            ImportScenarioDialog preview = new ImportScenarioDialog(dlg.FileNames, isDirectoryMode: false);
            if (preview.ShowDialog() == true)
            {
                try
                {
                    IList<ScenarioRecord> imported = _sessionHost.Repository.ImportFiles(dlg.FileNames, preview.ResultOptions);
                    LoadScenariosFromDisk();
                    ShowInfo("Đã nhập thành công " + imported.Count + " kịch bản.");
                }
                catch (Exception ex)
                {
                    ShowError("Lỗi khi nhập kịch bản: " + ex.Message);
                }
            }
        }

        private void OnImportFolderClick(object sender, Wpf.RoutedEventArgs e)
        {
            using (WinForms.FolderBrowserDialog dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "Chọn thư mục chứa các tệp hoặc thư mục kịch bản để nhập";
                if (dlg.ShowDialog() != WinForms.DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    return;
                }

                ImportScenarioDialog preview = new ImportScenarioDialog(new[] { dlg.SelectedPath }, isDirectoryMode: true);
                if (preview.ShowDialog() == true)
                {
                    try
                    {
                        IList<ScenarioRecord> imported = _sessionHost.Repository.ImportDirectory(dlg.SelectedPath, recursive: true, options: preview.ResultOptions);
                        LoadScenariosFromDisk();
                        ShowInfo("Đã nhập thành công " + imported.Count + " kịch bản từ thư mục.");
                    }
                    catch (Exception ex)
                    {
                        ShowError("Lỗi khi nhập thư mục: " + ex.Message);
                    }
                }
            }
        }

        private void OnNewScenarioClick(object sender, Wpf.RoutedEventArgs e)
        {
            InitializeEditorForm();
            MainTabs.SelectedIndex = 1;
        }

        private void OnExportZipClick(object sender, Wpf.RoutedEventArgs e)
        {
            List<string> selectedIds = GetCheckedScenarioIds();
            if (selectedIds.Count == 0 && ScenariosDataGrid.SelectedItem is ScenarioListRow currentRow)
            {
                selectedIds.Add(currentRow.Id);
            }

            if (selectedIds.Count == 0)
            {
                ShowWarning("Hãy đánh dấu chọn ít nhất 1 kịch bản hoặc chọn 1 dòng để xuất ZIP.");
                return;
            }

            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Xuất kịch bản ra tệp ZIP",
                Filter = "Gói nén ZIP (*.zip)|*.zip",
                FileName = selectedIds.Count == 1 ? "kich_ban_xuat.zip" : "bo_kich_ban.zip"
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    if (selectedIds.Count == 1)
                    {
                        _sessionHost.Repository.ExportToZip(selectedIds[0], dlg.FileName);
                    }
                    else
                    {
                        _sessionHost.Repository.ExportMultipleToZip(selectedIds, dlg.FileName);
                    }

                    ShowInfo("Đã xuất gói kịch bản tới:\n" + dlg.FileName);
                }
                catch (Exception ex)
                {
                    ShowError("Xuất ZIP thất bại: " + ex.Message);
                }
            }
        }

        private void OnMoveUpClick(object sender, Wpf.RoutedEventArgs e)
        {
            ScenarioListRow row = ScenariosDataGrid.SelectedItem as ScenarioListRow;
            if (row == null)
            {
                return;
            }

            int idx = _orderedIds.IndexOf(row.Id);
            if (idx > 0)
            {
                _orderedIds.RemoveAt(idx);
                _orderedIds.Insert(idx - 1, row.Id);
                ApplyFilters();
                SelectRowById(row.Id);
            }
        }

        private void OnMoveDownClick(object sender, Wpf.RoutedEventArgs e)
        {
            ScenarioListRow row = ScenariosDataGrid.SelectedItem as ScenarioListRow;
            if (row == null)
            {
                return;
            }

            int idx = _orderedIds.IndexOf(row.Id);
            if (idx >= 0 && idx < _orderedIds.Count - 1)
            {
                _orderedIds.RemoveAt(idx);
                _orderedIds.Insert(idx + 1, row.Id);
                ApplyFilters();
                SelectRowById(row.Id);
            }
        }

        private void OnSearchTextChanged(object sender, Wpf.Controls.TextChangedEventArgs e)
        {
            if (IsLoaded)
            {
                ApplyFilters();
            }
        }

        private void OnFilterSelectionChanged(object sender, Wpf.Controls.SelectionChangedEventArgs e)
        {
            if (IsLoaded)
            {
                ApplyFilters();
            }
        }

        private void OnRowEditClick(object sender, Wpf.RoutedEventArgs e)
        {
            string id = ((Wpf.FrameworkElement)sender).Tag as string;
            ScenarioRecord rec = _sessionHost.Repository.GetById(id);
            if (rec == null)
            {
                return;
            }

            LoadRecordIntoEditor(rec);
            MainTabs.SelectedIndex = 1;
        }

        private void OnRowDuplicateClick(object sender, Wpf.RoutedEventArgs e)
        {
            string id = ((Wpf.FrameworkElement)sender).Tag as string;
            try
            {
                _sessionHost.Repository.Duplicate(id, null);
                LoadScenariosFromDisk();
            }
            catch (Exception ex)
            {
                ShowError("Không thể nhân bản kịch bản: " + ex.Message);
            }
        }

        private void OnRowDeleteClick(object sender, Wpf.RoutedEventArgs e)
        {
            string id = ((Wpf.FrameworkElement)sender).Tag as string;
            ScenarioRecord rec = _sessionHost.Repository.GetById(id);
            if (rec == null)
            {
                return;
            }

            Wpf.MessageBoxResult confirm = Wpf.MessageBox.Show(
                "Xóa vĩnh viễn kịch bản '" + rec.Metadata.Name + "' khỏi thư mục?",
                "Xác nhận xóa",
                Wpf.MessageBoxButton.YesNo,
                Wpf.MessageBoxImage.Warning);

            if (confirm == Wpf.MessageBoxResult.Yes)
            {
                _sessionHost.Repository.Delete(id);
                _checkedIds.Remove(id);
                if (string.Equals(_editingScenarioId, id, StringComparison.OrdinalIgnoreCase))
                {
                    InitializeEditorForm();
                }
                LoadScenariosFromDisk();
            }
        }

        private void OnExecutionScopeChanged(object sender, Wpf.Controls.SelectionChangedEventArgs e)
        {
            FilterOption<ExecutionScope> selected = ExecutionScopeCombo.SelectedItem as FilterOption<ExecutionScope>;
            if (BatchFolderRow != null && selected != null)
            {
                BatchFolderRow.Visibility = selected.Value == ExecutionScope.BatchFolder
                    ? Wpf.Visibility.Visible
                    : Wpf.Visibility.Collapsed;
            }
        }

        private void OnBrowseBatchFolderClick(object sender, Wpf.RoutedEventArgs e)
        {
            using (WinForms.FolderBrowserDialog dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "Chọn thư mục chứa các tệp Inventor (.ipt, .iam, .idw, .dwg, .ipn)";
                if (!string.IsNullOrWhiteSpace(BatchFolderTextBox.Text) && Directory.Exists(BatchFolderTextBox.Text))
                {
                    dlg.SelectedPath = BatchFolderTextBox.Text;
                }

                if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                {
                    BatchFolderTextBox.Text = dlg.SelectedPath;
                }
            }
        }

        private void OnRunSelectedClick(object sender, Wpf.RoutedEventArgs e)
        {
            List<ScenarioRecord> toRun = GetCheckedScenariosInOrder();
            if (toRun.Count == 0 && ScenariosDataGrid.SelectedItem is ScenarioListRow singleRow)
            {
                toRun.Add(singleRow.Record);
            }

            if (toRun.Count == 0)
            {
                ShowWarning("Vui lòng đánh dấu chọn ít nhất 1 kịch bản để chạy.");
                return;
            }

            FilterOption<ExecutionScope> scopeOpt = ExecutionScopeCombo.SelectedItem as FilterOption<ExecutionScope>;
            ExecutionScope scope = scopeOpt != null ? scopeOpt.Value : ExecutionScope.ActiveDocument;
            string batchFolder = BatchFolderTextBox.Text ?? string.Empty;

            if (scope == ExecutionScope.BatchFolder && !Directory.Exists(batchFolder))
            {
                ShowWarning("Vui lòng chọn thư mục CAD hợp lệ cho chế độ chạy hàng loạt.");
                return;
            }

            _runCts = new CancellationTokenSource();
            BtnRunSelected.IsEnabled = false;
            BtnCancelRun.IsEnabled = true;
            RunProgressBar.Value = 0;
            RunStatusText.Text = "Đang chuẩn bị thực thi...";
            PumpDispatcher();

            try
            {
                BatchRunReport report = _sessionHost.RunScenarios(
                    toRun,
                    scope,
                    batchFolder,
                    BatchRecursiveCheckBox.IsChecked == true,
                    DryRunCheckBox.IsChecked == true,
                    (current, total, statusText) =>
                    {
                        RunProgressBar.Value = total > 0 ? (current * 100.0 / total) : 0;
                        RunStatusText.Text = string.Format("[{0}/{1}] {2}", current, total, statusText);
                        PumpDispatcher();
                    },
                    entry =>
                    {
                        _logRows.Add(new LogRow(entry));
                    },
                    _runCts.Token);

                _lastReport = report;
                RunProgressBar.Value = 100;
                RunStatusText.Text = string.Format("Hoàn tất: {0} thành công, {1} bỏ qua, {2} lỗi",
                    report.SucceededCount, report.SkippedCount, report.FailedCount);
                LogSummaryText.Text = RunStatusText.Text;

                if (report.FailedCount > 0)
                {
                    MainTabs.SelectedIndex = 2;
                }
            }
            catch (Exception ex)
            {
                RunStatusText.Text = "Lỗi: " + ex.Message;
                ShowError("Thực thi gặp lỗi:\n" + ex.Message);
            }
            finally
            {
                BtnRunSelected.IsEnabled = true;
                BtnCancelRun.IsEnabled = false;
                if (_runCts != null)
                {
                    _runCts.Dispose();
                    _runCts = null;
                }
            }
        }

        private void OnCancelRunClick(object sender, Wpf.RoutedEventArgs e)
        {
            if (_runCts != null && !_runCts.IsCancellationRequested)
            {
                _runCts.Cancel();
                RunStatusText.Text = "Đang hủy tiến trình...";
            }
        }

        private void OnEditEngineChanged(object sender, Wpf.Controls.SelectionChangedEventArgs e)
        {
            if (JsonQuickInsertPanel == null || EditEngineCombo.SelectedValue == null)
            {
                return;
            }

            ScenarioEngineType engine = (ScenarioEngineType)EditEngineCombo.SelectedValue;
            JsonQuickInsertPanel.Visibility = engine == ScenarioEngineType.JsonWorkflow
                ? Wpf.Visibility.Visible
                : Wpf.Visibility.Collapsed;

            if (_editingScenarioId == null && string.IsNullOrWhiteSpace(EditNameTextBox.Text))
            {
                EditContentTextBox.Text = BuildTemplateForEngine(engine);
            }
        }

        private void OnInsertStepDxfClick(object sender, Wpf.RoutedEventArgs e)
        {
            AppendStepToJsonEditor(new WorkflowStep
            {
                Name = "Xuất DXF kim loại tấm",
                ActionType = WorkflowActionTypes.ExportFlatPatternDxf,
                Parameters = new Dictionary<string, string>
                {
                    { "outputPath", "{outputDir}\\DXF\\{PartNumber}_{Material}_{Thickness}mm.dxf" },
                    { "onlyIfSheetMetal", "true" }
                }
            });
        }

        private void OnInsertStepStepClick(object sender, Wpf.RoutedEventArgs e)
        {
            AppendStepToJsonEditor(new WorkflowStep
            {
                Name = "Xuất STEP 3D",
                ActionType = WorkflowActionTypes.ExportStep,
                Parameters = new Dictionary<string, string>
                {
                    { "outputPath", "{outputDir}\\STEP\\{PartNumber}_{Revision}.stp" }
                }
            });
        }

        private void OnInsertStepPdfClick(object sender, Wpf.RoutedEventArgs e)
        {
            AppendStepToJsonEditor(new WorkflowStep
            {
                Name = "Xuất bản vẽ PDF",
                ActionType = WorkflowActionTypes.ExportPdf,
                Parameters = new Dictionary<string, string>
                {
                    { "outputPath", "{outputDir}\\PDF\\{FileName}_{Revision}.pdf" },
                    { "allSheets", "true" }
                }
            });
        }

        private void OnInsertStepBomClick(object sender, Wpf.RoutedEventArgs e)
        {
            AppendStepToJsonEditor(new WorkflowStep
            {
                Name = "Xuất bảng BOM CSV",
                ActionType = WorkflowActionTypes.ExportBomCsv,
                Parameters = new Dictionary<string, string>
                {
                    { "outputPath", "{outputDir}\\BOM\\{FileName}_BOM.csv" },
                    { "bomViewType", "Structured" },
                    { "includePhantom", "false" }
                }
            });
        }

        private void OnInsertStepIPropClick(object sender, Wpf.RoutedEventArgs e)
        {
            AppendStepToJsonEditor(new WorkflowStep
            {
                Name = "Ghi thuộc tính Revision",
                ActionType = WorkflowActionTypes.SetIProperty,
                Parameters = new Dictionary<string, string>
                {
                    { "set", "Summary" },
                    { "name", "Revision Number" },
                    { "value", "R01" }
                }
            });
        }

        private void OnInsertStepSubScenarioClick(object sender, Wpf.RoutedEventArgs e)
        {
            AppendStepToJsonEditor(new WorkflowStep
            {
                Name = "Gọi kịch bản con",
                ActionType = WorkflowActionTypes.RunScenario,
                Parameters = new Dictionary<string, string>
                {
                    { "scenario", "Ten_Kich_Ban_Con" }
                }
            });
        }

        private void OnValidateEditorClick(object sender, Wpf.RoutedEventArgs e)
        {
            ScenarioMetadata meta = BuildMetadataFromEditor();
            ValidationResult metaRes = ScenarioValidator.ValidateMetadata(meta);
            ValidationResult bodyRes = meta.Engine == ScenarioEngineType.DllPlugin
                ? new ValidationResult()
                : ScenarioValidator.ValidateEntryText(meta.Engine, EditContentTextBox.Text);

            List<string> allErrors = new List<string>();
            allErrors.AddRange(metaRes.Errors);
            allErrors.AddRange(bodyRes.Errors);

            if (allErrors.Count == 0)
            {
                ShowInfo("Kịch bản hợp lệ, sẵn sàng lưu và chạy.");
            }
            else
            {
                ShowWarning("Phát hiện lỗi:\n- " + string.Join("\n- ", allErrors));
            }
        }

        private void OnSaveEditorClick(object sender, Wpf.RoutedEventArgs e)
        {
            try
            {
                ScenarioMetadata meta = BuildMetadataFromEditor();
                ValidationResult bodyRes = meta.Engine == ScenarioEngineType.DllPlugin
                    ? new ValidationResult()
                    : ScenarioValidator.ValidateEntryText(meta.Engine, EditContentTextBox.Text);

                if (!bodyRes.IsValid)
                {
                    ShowWarning("Nội dung chưa hợp lệ:\n- " + string.Join("\n- ", bodyRes.Errors));
                    return;
                }

                ScenarioRecord saved;
                if (string.IsNullOrWhiteSpace(_editingScenarioId))
                {
                    saved = _sessionHost.Repository.Create(meta, EditContentTextBox.Text);
                }
                else
                {
                    string updatedBody = meta.Engine == ScenarioEngineType.DllPlugin ? null : EditContentTextBox.Text;
                    saved = _sessionHost.Repository.Update(_editingScenarioId, meta, updatedBody);
                }

                LoadRecordIntoEditor(saved);
                LoadScenariosFromDisk();
                ShowInfo("Đã lưu kịch bản '" + saved.Metadata.Name + "'.");
            }
            catch (Exception ex)
            {
                ShowError("Không thể lưu kịch bản: " + ex.Message);
            }
        }

        private void OnResetEditorClick(object sender, Wpf.RoutedEventArgs e)
        {
            InitializeEditorForm();
        }

        private void OnClearLogsClick(object sender, Wpf.RoutedEventArgs e)
        {
            _logRows.Clear();
            LogSummaryText.Text = "Đã xóa nhật ký.";
        }

        private void OnExportLogCsvClick(object sender, Wpf.RoutedEventArgs e)
        {
            BatchRunReport report = BuildReportFromCurrentLogs();
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Xuất nhật ký ra CSV",
                Filter = "Tệp CSV (*.csv)|*.csv",
                FileName = "InventorFlow_NhatKy_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv"
            };

            if (dlg.ShowDialog() == true)
            {
                ScenarioExecutionOrchestrator.ExportReportCsv(report, dlg.FileName);
                ShowInfo("Đã xuất nhật ký CSV tới:\n" + dlg.FileName);
            }
        }

        private void OnExportLogTxtClick(object sender, Wpf.RoutedEventArgs e)
        {
            BatchRunReport report = BuildReportFromCurrentLogs();
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Xuất nhật ký ra TXT",
                Filter = "Tệp văn bản (*.txt)|*.txt",
                FileName = "InventorFlow_NhatKy_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt"
            };

            if (dlg.ShowDialog() == true)
            {
                ScenarioExecutionOrchestrator.ExportReportText(report, dlg.FileName);
                ShowInfo("Đã xuất nhật ký TXT tới:\n" + dlg.FileName);
            }
        }

        private void LoadRecordIntoEditor(ScenarioRecord rec)
        {
            ScenarioMetadata m = rec.Metadata;
            _editingScenarioId = m.Id;
            EditNameTextBox.Text = m.Name ?? string.Empty;
            EditCategoryTextBox.Text = m.Category ?? "Chung";
            EditTagsTextBox.Text = m.Tags != null ? string.Join(", ", m.Tags) : string.Empty;
            EditDescriptionTextBox.Text = m.Description ?? string.Empty;

            if (m.Engine == ScenarioEngineType.DllPlugin)
            {
                EditEngineCombo.IsEnabled = false;
                EditContentTextBox.IsReadOnly = true;
                EditContentTextBox.Text = "// Tệp tiện ích .dll đã biên dịch: " + rec.EntryFilePath;
            }
            else
            {
                EditEngineCombo.IsEnabled = false;
                EditEngineCombo.SelectedValue = m.Engine;
                EditContentTextBox.IsReadOnly = false;
                EditContentTextBox.Text = _sessionHost.Repository.ReadEntryText(rec);
            }

            List<DocumentKind> targets = m.TargetDocTypes ?? new List<DocumentKind>();
            ChkDocAny.IsChecked = targets.Contains(DocumentKind.Any);
            ChkDocPart.IsChecked = targets.Contains(DocumentKind.Part);
            ChkDocAssembly.IsChecked = targets.Contains(DocumentKind.Assembly);
            ChkDocDrawing.IsChecked = targets.Contains(DocumentKind.Drawing);
            ChkDocPresentation.IsChecked = targets.Contains(DocumentKind.Presentation);
            ChkStopOnError.IsChecked = m.StopOnError;

            EditVariablesTextBox.Text = m.Variables != null
                ? string.Join(Environment.NewLine, m.Variables.Select(kvp => kvp.Key + "=" + kvp.Value))
                : string.Empty;

            EditorModeStatusText.Text = "Đang sửa: " + m.Name + " (" + VietnameseDisplayNames.FormatEngine(m.Engine) + ")";
        }

        private ScenarioMetadata BuildMetadataFromEditor()
        {
            ScenarioMetadata existingMeta = !string.IsNullOrWhiteSpace(_editingScenarioId)
                ? _sessionHost.Repository.GetById(_editingScenarioId)?.Metadata
                : null;

            ScenarioEngineType engine = existingMeta != null
                ? existingMeta.Engine
                : (EditEngineCombo.SelectedValue is ScenarioEngineType selected ? selected : ScenarioEngineType.JsonWorkflow);

            List<DocumentKind> docTypes = new List<DocumentKind>();
            if (ChkDocAny.IsChecked == true) docTypes.Add(DocumentKind.Any);
            if (ChkDocPart.IsChecked == true) docTypes.Add(DocumentKind.Part);
            if (ChkDocAssembly.IsChecked == true) docTypes.Add(DocumentKind.Assembly);
            if (ChkDocDrawing.IsChecked == true) docTypes.Add(DocumentKind.Drawing);
            if (ChkDocPresentation.IsChecked == true) docTypes.Add(DocumentKind.Presentation);
            if (docTypes.Count == 0) docTypes.Add(DocumentKind.Any);

            Dictionary<string, string> variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = (EditVariablesTextBox.Text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if (!string.IsNullOrEmpty(key))
                    {
                        variables[key] = val;
                    }
                }
            }

            List<string> tags = (EditTagsTextBox.Text ?? string.Empty)
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();

            return new ScenarioMetadata
            {
                Id = existingMeta != null ? existingMeta.Id : string.Empty,
                Name = (EditNameTextBox.Text ?? string.Empty).Trim(),
                Description = (EditDescriptionTextBox.Text ?? string.Empty).Trim(),
                Category = string.IsNullOrWhiteSpace(EditCategoryTextBox.Text) ? "Chung" : EditCategoryTextBox.Text.Trim(),
                Tags = tags,
                Engine = engine,
                EntryFile = existingMeta != null ? existingMeta.EntryFile : FolderScenarioRepository.GetDefaultEntryFileName(engine),
                TargetDocTypes = docTypes,
                Variables = variables,
                StopOnError = ChkStopOnError.IsChecked == true,
                Enabled = true
            };
        }

        private void AppendStepToJsonEditor(WorkflowStep newStep)
        {
            try
            {
                WorkflowDefinition workflow = string.IsNullOrWhiteSpace(EditContentTextBox.Text)
                    ? new WorkflowDefinition()
                    : ScenarioValidator.ParseWorkflowJson(EditContentTextBox.Text);

                if (workflow.Steps == null)
                {
                    workflow.Steps = new List<WorkflowStep>();
                }

                newStep.Order = workflow.Steps.Count + 1;
                workflow.Steps.Add(newStep);
                EditContentTextBox.Text = JsonConvert.SerializeObject(workflow, Formatting.Indented);
            }
            catch (Exception ex)
            {
                ShowError("Không thể chèn bước vì JSON hiện tại không hợp lệ:\n" + ex.Message);
            }
        }

        private List<string> GetCheckedScenarioIds()
        {
            List<string> result = new List<string>();
            for (int i = 0; i < _displayedRows.Count; i++)
            {
                if (_displayedRows[i].IsSelected)
                {
                    result.Add(_displayedRows[i].Id);
                }
            }
            return result;
        }

        private List<ScenarioRecord> GetCheckedScenariosInOrder()
        {
            List<ScenarioRecord> result = new List<ScenarioRecord>();
            for (int i = 0; i < _displayedRows.Count; i++)
            {
                if (_displayedRows[i].IsSelected)
                {
                    result.Add(_displayedRows[i].Record);
                }
            }
            return result;
        }

        private void SelectRowById(string id)
        {
            for (int i = 0; i < _displayedRows.Count; i++)
            {
                if (string.Equals(_displayedRows[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    ScenariosDataGrid.SelectedItem = _displayedRows[i];
                    break;
                }
            }
        }

        private BatchRunReport BuildReportFromCurrentLogs()
        {
            if (_lastReport != null)
            {
                return _lastReport;
            }

            return new BatchRunReport
            {
                Logs = _logRows.Select(r => r.Entry).ToList()
            };
        }

        private static string BuildDefaultJsonTemplate()
        {
            WorkflowDefinition def = new WorkflowDefinition
            {
                SchemaVersion = "1.0",
                Description = "Kịch bản xuất file tự động",
                Steps = new List<WorkflowStep>
                {
                    new WorkflowStep
                    {
                        Order = 1,
                        Name = "Xuất STEP",
                        ActionType = WorkflowActionTypes.ExportStep,
                        Parameters = new Dictionary<string, string>
                        {
                            { "outputPath", "{outputDir}\\STEP\\{PartNumber}.stp" }
                        }
                    }
                }
            };
            return JsonConvert.SerializeObject(def, Formatting.Indented);
        }

        private static string BuildTemplateForEngine(ScenarioEngineType engine)
        {
            switch (engine)
            {
                case ScenarioEngineType.ILogic:
                    return "' Mẫu quy tắc iLogic\nDim doc = ThisDoc.Document\nMessageBox.Show(\"Tài liệu hiện tại: \" & doc.DisplayName, \"InventorFlow\")\n";
                case ScenarioEngineType.CSharpScript:
                    return "// Đoạn mã C# có sẵn: app (Inventor.Application), doc (Inventor.Document), cad (ICadOperations), context\ncontext.LogInfo(\"Mã C#\", \"Thực thi\", \"Đang mở: \" + doc.DisplayName);\n";
                case ScenarioEngineType.ExternalProcess:
                    return "# Tập lệnh PowerShell nhận biến môi trường $env:INVENTORFLOW_DOC_PATH và $env:INVENTORFLOW_DOC_TYPE\nWrite-Output \"Đang xử lý $env:INVENTORFLOW_DOC_PATH\"\n";
                default:
                    return BuildDefaultJsonTemplate();
            }
        }

        private static void PumpDispatcher()
        {
            Wpf.Threading.DispatcherFrame frame = new Wpf.Threading.DispatcherFrame();
            Wpf.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                Wpf.Threading.DispatcherPriority.Background,
                new Wpf.Threading.DispatcherOperationCallback(arg =>
                {
                    ((Wpf.Threading.DispatcherFrame)arg).Continue = false;
                    return null;
                }),
                frame);
            Wpf.Threading.Dispatcher.PushFrame(frame);
        }

        private static void ShowInfo(string message)
        {
            Wpf.MessageBox.Show(message, "InventorFlow", Wpf.MessageBoxButton.OK, Wpf.MessageBoxImage.Information);
        }

        private static void ShowWarning(string message)
        {
            Wpf.MessageBox.Show(message, "InventorFlow", Wpf.MessageBoxButton.OK, Wpf.MessageBoxImage.Warning);
        }

        private static void ShowError(string message)
        {
            Wpf.MessageBox.Show(message, "InventorFlow", Wpf.MessageBoxButton.OK, Wpf.MessageBoxImage.Error);
        }

        private sealed class FilterOption<T>
        {
            public FilterOption(string label, T value)
            {
                Label = label;
                Value = value;
            }

            public string Label { get; private set; }
            public T Value { get; private set; }
        }

        private sealed class ScenarioListRow : INotifyPropertyChanged
        {
            private bool _isSelected;

            public ScenarioListRow(ScenarioRecord record, bool isSelected)
            {
                Record = record;
                _isSelected = isSelected;
            }

            public event PropertyChangedEventHandler PropertyChanged;

            public ScenarioRecord Record { get; private set; }
            public string Id { get { return Record.Metadata.Id; } }
            public string Name { get { return Record.Metadata.Name; } }
            public string Category { get { return Record.Metadata.Category; } }
            public string EngineLabel { get { return VietnameseDisplayNames.FormatEngine(Record.Metadata.Engine); } }

            public string TargetDocsLabel
            {
                get
                {
                    if (Record.Metadata.TargetDocTypes == null || Record.Metadata.TargetDocTypes.Count == 0)
                    {
                        return "Mọi loại";
                    }

                    return string.Join(", ", Record.Metadata.TargetDocTypes.Select(DocumentKindExtensions.ToShortExtensionLabel));
                }
            }

            public bool IsSelected
            {
                get { return _isSelected; }
                set
                {
                    if (_isSelected != value)
                    {
                        _isSelected = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IsSelected"));
                    }
                }
            }
        }

        private sealed class LogRow
        {
            public LogRow(LogEntry entry)
            {
                Entry = entry;
            }

            public LogEntry Entry { get; private set; }
            public string TimeText { get { return Entry.Timestamp.ToString("HH:mm:ss"); } }
            public string Severity { get { return VietnameseDisplayNames.FormatSeverity(Entry.Severity); } }
            public string ScenarioName { get { return Entry.ScenarioName; } }
            public string StepName { get { return Entry.StepName; } }
            public string Message { get { return Entry.Message; } }
            public string DocumentName
            {
                get
                {
                    return string.IsNullOrWhiteSpace(Entry.DocumentPath)
                        ? string.Empty
                        : Path.GetFileName(Entry.DocumentPath);
                }
            }
        }
    }
}
