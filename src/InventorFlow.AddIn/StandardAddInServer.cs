using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using InventorFlow.Executors;
using Inv = Inventor;
using Wpf = System.Windows;

namespace InventorFlow.AddIn
{
    /// <summary>
    /// Autodesk Inventor COM Add-in entry point.
    /// Automatically registers Ribbon buttons and the Dockable Scenario Manager window.
    /// </summary>
    [Guid(AddInConstants.AddInGuid)]
    [ComVisible(true)]
    public class StandardAddInServer : Inv.ApplicationAddInServer
    {
        private Inv.Application _inventorApp;
        private Inv.ButtonDefinition _togglePanelButton;
        private Inv.UserInterfaceEvents _uiEvents;
        private Inv.DockableWindow _dockableWindow;
        private DockablePanelHost _panelHost;
        private Wpf.Window _fallbackWindow;
        private InventorSessionHost _sessionHost;
        private readonly List<Inv.CommandControl> _addedControls = new List<Inv.CommandControl>();
        private readonly List<Inv.RibbonPanel> _addedPanels = new List<Inv.RibbonPanel>();

        static StandardAddInServer()
        {
#if NET48
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
#endif
        }

        public object Automation
        {
            get { return null; }
        }

        public void Activate(Inv.ApplicationAddInSite addInSiteObject, bool firstTime)
        {
            try
            {
                _inventorApp = addInSiteObject.Application;
                _sessionHost = new InventorSessionHost(_inventorApp, AddInConstants.GetDefaultScenariosRoot());

                Inv.ControlDefinitions ctrlDefs = _inventorApp.CommandManager.ControlDefinitions;
                _togglePanelButton = ctrlDefs.AddButtonDefinition(
                    "Quản lý\nKịch bản",
                    AddInConstants.TogglePanelButtonInternalName,
                    Inv.CommandTypesEnum.kNonShapeEditCmdType,
                    AddInConstants.AddInGuidWithBraces,
                    "Nhập, quản lý và chạy tự động các kịch bản cho Autodesk Inventor",
                    "Mở bảng Quản lý Kịch bản InventorFlow",
                    null,
                    null,
                    Inv.ButtonDisplayEnum.kDisplayTextInLearningMode);

                _togglePanelButton.OnExecute += OnTogglePanelExecute;

                _uiEvents = _inventorApp.UserInterfaceManager.UserInterfaceEvents;
                _uiEvents.OnResetRibbonInterface += OnResetRibbonInterface;

                if (firstTime)
                {
                    AddRibbonButtons();
                }

                InitializeDockablePanel();
            }
            catch (Exception ex)
            {
                Wpf.MessageBox.Show(
                    "Không thể khởi tạo Add-in InventorFlow:\n" + ex.Message,
                    "InventorFlow",
                    Wpf.MessageBoxButton.OK,
                    Wpf.MessageBoxImage.Error);
            }
        }

        public void Deactivate()
        {
            try
            {
                if (_togglePanelButton != null)
                {
                    _togglePanelButton.OnExecute -= OnTogglePanelExecute;
                }

                if (_uiEvents != null)
                {
                    _uiEvents.OnResetRibbonInterface -= OnResetRibbonInterface;
                }

                for (int i = 0; i < _addedControls.Count; i++)
                {
                    try
                    {
                        _addedControls[i].Delete();
                    }
                    catch
                    {
                    }
                }
                _addedControls.Clear();

                for (int i = 0; i < _addedPanels.Count; i++)
                {
                    try
                    {
                        _addedPanels[i].Delete();
                    }
                    catch
                    {
                    }
                }
                _addedPanels.Clear();

                if (_fallbackWindow != null)
                {
                    _fallbackWindow.Close();
                    _fallbackWindow = null;
                }

                if (_dockableWindow != null)
                {
                    _dockableWindow.Visible = false;
                    _dockableWindow = null;
                }

                if (_panelHost != null)
                {
                    _panelHost.Dispose();
                    _panelHost = null;
                }

                ReleaseComObject(_togglePanelButton);
                ReleaseComObject(_uiEvents);
                ReleaseComObject(_inventorApp);
            }
            finally
            {
                _togglePanelButton = null;
                _uiEvents = null;
                _inventorApp = null;
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        public void ExecuteCommand(int commandID)
        {
            // No legacy command IDs used; Ribbon uses ButtonDefinition.OnExecute.
        }

        private void OnTogglePanelExecute(Inv.NameValueMap context)
        {
            try
            {
                if (_dockableWindow != null)
                {
                    _dockableWindow.Visible = !_dockableWindow.Visible;
                    return;
                }

                if (_fallbackWindow == null || !_fallbackWindow.IsVisible)
                {
                    _fallbackWindow = DockablePanelHost.CreateFallbackFloatingWindow(_sessionHost);
                    _fallbackWindow.Show();
                }
                else
                {
                    _fallbackWindow.Activate();
                }
            }
            catch (Exception ex)
            {
                Wpf.MessageBox.Show(
                    "Không thể bật/tắt cửa sổ InventorFlow:\n" + ex.Message,
                    "InventorFlow",
                    Wpf.MessageBoxButton.OK,
                    Wpf.MessageBoxImage.Warning);
            }
        }

        private void OnResetRibbonInterface(Inv.NameValueMap context)
        {
            AddRibbonButtons();
        }

        private void AddRibbonButtons()
        {
            if (_inventorApp == null || _togglePanelButton == null)
            {
                return;
            }

            string[] ribbonNames = new[] { "ZeroDoc", "Part", "Assembly", "Drawing", "Presentation" };
            Inv.Ribbons ribbons = _inventorApp.UserInterfaceManager.Ribbons;

            for (int i = 0; i < ribbonNames.Length; i++)
            {
                try
                {
                    Inv.Ribbon ribbon = ribbons[ribbonNames[i]];
                    Inv.RibbonTab toolsTab = FindOrFallbackToolsTab(ribbon);
                    if (toolsTab == null)
                    {
                        continue;
                    }

                    string panelInternalName = AddInConstants.PanelInternalName + "_" + ribbonNames[i];
                    Inv.RibbonPanel panel = FindPanel(toolsTab, panelInternalName);
                    if (panel == null)
                    {
                        panel = toolsTab.RibbonPanels.Add(
                            AddInConstants.PanelDisplayName,
                            panelInternalName,
                            AddInConstants.AddInGuidWithBraces);
                        _addedPanels.Add(panel);
                    }

                    if (!HasButtonControl(panel, _togglePanelButton.InternalName))
                    {
                        Inv.CommandControl ctrl = panel.CommandControls.AddButton(_togglePanelButton, useLargeIcon: true);
                        _addedControls.Add(ctrl);
                    }
                }
                catch
                {
                    // Skip ribbon environments unavailable in current Inventor configuration.
                }
            }
        }

        private void InitializeDockablePanel()
        {
            try
            {
                _panelHost = new DockablePanelHost(_sessionHost);
                _dockableWindow = DockablePanelHost.CreateInventorDockableWindow(
                    _inventorApp,
                    AddInConstants.AddInGuidWithBraces,
                    _panelHost);
            }
            catch
            {
                // DockableWindow creation may fail on headless/older contexts; fallback floating WPF Window handles it on click.
                _dockableWindow = null;
            }
        }

        private static Inv.RibbonTab FindOrFallbackToolsTab(Inv.Ribbon ribbon)
        {
            foreach (Inv.RibbonTab tab in ribbon.RibbonTabs)
            {
                if (string.Equals(tab.InternalName, AddInConstants.TabInternalName, StringComparison.OrdinalIgnoreCase))
                {
                    return tab;
                }
            }

            return ribbon.RibbonTabs.Count > 0 ? ribbon.RibbonTabs[1] : null;
        }

        private static Inv.RibbonPanel FindPanel(Inv.RibbonTab tab, string internalName)
        {
            foreach (Inv.RibbonPanel panel in tab.RibbonPanels)
            {
                if (string.Equals(panel.InternalName, internalName, StringComparison.OrdinalIgnoreCase))
                {
                    return panel;
                }
            }

            return null;
        }

        private static bool HasButtonControl(Inv.RibbonPanel panel, string buttonInternalName)
        {
            foreach (Inv.CommandControl ctrl in panel.CommandControls)
            {
                if (ctrl.ControlDefinition != null
                    && string.Equals(ctrl.ControlDefinition.InternalName, buttonInternalName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static void ReleaseComObject(object obj)
        {
            try
            {
                if (obj != null && Marshal.IsComObject(obj))
                {
                    Marshal.ReleaseComObject(obj);
                }
            }
            catch
            {
            }
        }

#if NET48
        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            try
            {
                string assemblyName = new AssemblyName(args.Name).Name;
                string addInDir = Path.GetDirectoryName(typeof(StandardAddInServer).Assembly.Location);
                if (!string.IsNullOrWhiteSpace(addInDir))
                {
                    string candidate = Path.Combine(addInDir, assemblyName + ".dll");
                    if (File.Exists(candidate))
                    {
                        return Assembly.LoadFrom(candidate);
                    }
                }
            }
            catch
            {
            }

            return null;
        }
#endif
    }
}
