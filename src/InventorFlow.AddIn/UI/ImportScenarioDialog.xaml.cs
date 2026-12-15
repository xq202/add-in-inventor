using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using InventorFlow.Contracts;
using InventorFlow.Core;
using Wpf = System.Windows;

namespace InventorFlow.AddIn.UI
{
    public partial class ImportScenarioDialog : Wpf.Window
    {
        private readonly IList<string> _sourcePaths;
        private readonly bool _isDirectoryMode;

        public ImportScenarioDialog(IList<string> sourcePaths, bool isDirectoryMode)
        {
            InitializeComponent();
            _sourcePaths = sourcePaths ?? new List<string>();
            _isDirectoryMode = isDirectoryMode;
            PopulatePreview();
        }

        public ImportOptions ResultOptions { get; private set; }

        private void PopulatePreview()
        {
            List<ImportPreviewItem> items = new List<ImportPreviewItem>();

            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                string path = _sourcePaths[i];
                if (_isDirectoryMode && Directory.Exists(path))
                {
                    items.Add(new ImportPreviewItem
                    {
                        DisplayName = Path.GetFileName(path) + " (Thư mục)",
                        DetectedEngine = "Quét tự động",
                        SourcePath = path
                    });
                }
                else if (File.Exists(path))
                {
                    string ext = Path.GetExtension(path).ToLowerInvariant();
                    string engineLabel;
                    if (ext == ".zip")
                    {
                        engineLabel = "Gói nén ZIP";
                    }
                    else
                    {
                        ScenarioEngineType? detected = FolderScenarioRepository.DetectEngineFromExtension(path);
                        engineLabel = detected.HasValue
                            ? VietnameseDisplayNames.FormatEngine(detected.Value)
                            : "Không hỗ trợ";
                    }

                    items.Add(new ImportPreviewItem
                    {
                        DisplayName = Path.GetFileName(path),
                        DetectedEngine = engineLabel,
                        SourcePath = path
                    });
                }
            }

            PreviewGrid.ItemsSource = items;
        }

        private void OnAutoTargetChanged(object sender, Wpf.RoutedEventArgs e)
        {
            if (ChkTargetAuto == null)
            {
                return;
            }

            bool manual = ChkTargetAuto.IsChecked != true;
            if (ChkTargetAny != null) ChkTargetAny.IsEnabled = manual;
            if (ChkTargetPart != null) ChkTargetPart.IsEnabled = manual;
            if (ChkTargetAssembly != null) ChkTargetAssembly.IsEnabled = manual;
            if (ChkTargetDrawing != null) ChkTargetDrawing.IsEnabled = manual;
            if (ChkTargetPresentation != null) ChkTargetPresentation.IsEnabled = manual;
        }

        private void OnCancelClick(object sender, Wpf.RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void OnImportClick(object sender, Wpf.RoutedEventArgs e)
        {
            List<DocumentKind> targetDocs = null;
            if (ChkTargetAuto.IsChecked != true)
            {
                targetDocs = new List<DocumentKind>();
                if (ChkTargetAny.IsChecked == true) targetDocs.Add(DocumentKind.Any);
                if (ChkTargetPart.IsChecked == true) targetDocs.Add(DocumentKind.Part);
                if (ChkTargetAssembly.IsChecked == true) targetDocs.Add(DocumentKind.Assembly);
                if (ChkTargetDrawing.IsChecked == true) targetDocs.Add(DocumentKind.Drawing);
                if (ChkTargetPresentation.IsChecked == true) targetDocs.Add(DocumentKind.Presentation);

                if (targetDocs.Count == 0)
                {
                    targetDocs.Add(DocumentKind.Any);
                }
            }

            List<string> tags = (TagsTextBox.Text ?? string.Empty)
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();

            ResultOptions = new ImportOptions
            {
                Category = string.IsNullOrWhiteSpace(CategoryTextBox.Text) ? "Đã nhập" : CategoryTextBox.Text.Trim(),
                Tags = tags,
                TargetDocTypes = targetDocs,
                OverwriteExisting = OverwriteCheckBox.IsChecked == true
            };

            DialogResult = true;
            Close();
        }

        private sealed class ImportPreviewItem
        {
            public string DisplayName { get; set; }
            public string DetectedEngine { get; set; }
            public string SourcePath { get; set; }
        }
    }
}
