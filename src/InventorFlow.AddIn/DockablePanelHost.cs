using System;
using System.Windows.Forms.Integration;
using InventorFlow.AddIn.UI;
using InventorFlow.Executors;
using Inv = Inventor;
using WinForms = System.Windows.Forms;
using Wpf = System.Windows;

namespace InventorFlow.AddIn
{
    /// <summary>
    /// WinForms host control wrapping the WPF MainControl inside ElementHost
    /// so it can be embedded into an Inventor DockableWindow cleanly.
    /// </summary>
    public class DockablePanelHost : WinForms.UserControl
    {
        private readonly ElementHost _elementHost;
        private readonly MainControl _mainControl;

        public DockablePanelHost(InventorSessionHost sessionHost)
        {
            if (sessionHost == null)
            {
                throw new ArgumentNullException(nameof(sessionHost));
            }

            _mainControl = new MainControl(sessionHost);
            _elementHost = new ElementHost
            {
                Dock = WinForms.DockStyle.Fill,
                Child = _mainControl
            };

            Controls.Add(_elementHost);
        }

        public MainControl MainControl
        {
            get { return _mainControl; }
        }

        public static Inv.DockableWindow CreateInventorDockableWindow(
            Inv.Application app,
            string clientIdWithBraces,
            DockablePanelHost host)
        {
            Inv.UserInterfaceManager uiMgr = app.UserInterfaceManager;
            Inv.DockableWindows dockWindows = uiMgr.DockableWindows;

            Inv.DockableWindow window = dockWindows.Add(
                clientIdWithBraces,
                AddInConstants.DockableWindowInternalName,
                "InventorFlow - Quản lý Kịch bản Tự động");

            window.AddChild(host.Handle.ToInt64());
            window.DisabledDockingStates = Inv.DockingStateEnum.kDockTop | Inv.DockingStateEnum.kDockBottom;
            window.DockingState = Inv.DockingStateEnum.kDockRight;
            window.ShowVisibilityCheckBox = true;
            window.Visible = false;
            return window;
        }

        public static Wpf.Window CreateFallbackFloatingWindow(InventorSessionHost sessionHost)
        {
            Wpf.Window fallback = new Wpf.Window
            {
                Title = "InventorFlow - Quản lý Kịch bản Tự động",
                Width = 900,
                Height = 680,
                Content = new MainControl(sessionHost),
                WindowStartupLocation = Wpf.WindowStartupLocation.CenterScreen
            };
            return fallback;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _elementHost.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
