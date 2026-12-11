using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Delete_Duplicates.Views;
using System;
using System.Diagnostics;
using System.Windows.Interop;

namespace Delete_Duplicates.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class StartupCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                var uiApp = commandData.Application;
                var window = new DuplicateScannerWindow(uiApp);

                var helper = new WindowInteropHelper(window);
                helper.Owner = Process.GetCurrentProcess().MainWindowHandle;

                window.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}
