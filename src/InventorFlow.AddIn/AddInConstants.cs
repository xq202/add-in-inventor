using System;
using System.IO;

namespace InventorFlow.AddIn
{
    internal static class AddInConstants
    {
        public const string AddInGuid = "E7A4C8B2-6F19-4D3A-9C52-8B1E4F20A6D1";
        public const string AddInGuidWithBraces = "{E7A4C8B2-6F19-4D3A-9C52-8B1E4F20A6D1}";

        public const string TabInternalName = "id_TabTools";
        public const string PanelInternalName = "InventorFlow_ToolsPanel";
        public const string PanelDisplayName = "Tự động hóa";
        public const string TogglePanelButtonInternalName = "InventorFlow_TogglePanelBtn";
        public const string DockableWindowInternalName = "InventorFlow_MainDockWindow";

        public static string GetDefaultScenariosRoot()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "InventorFlow", "Scenarios");
        }
    }
}
