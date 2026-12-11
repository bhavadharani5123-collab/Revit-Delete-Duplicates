using Autodesk.Revit.UI;
using System;
using System.Reflection;
using System.Windows.Media.Imaging;

namespace Delete_Duplicates
{
    public class Application : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication app)
        {
            string tab       = "Delete_Duplicates";
            string panelName = "Commands";

            try { app.CreateRibbonTab(tab); } catch { }

            RibbonPanel? panel = null;
            try
            {
                panel = app.CreateRibbonPanel(tab, panelName);
            }
            catch
            {
                panel = app.GetRibbonPanels(tab).Find(x => x.Name == panelName);
            }

            string assemblyPath = Assembly.GetExecutingAssembly().Location;

            PushButtonData executeBtn = new(
                "DeleteDuplicatesCommand",
                "DD",
                assemblyPath,
                "Delete_Duplicates.Commands.StartupCommand")
            {
                Image      = new BitmapImage(new Uri("pack://application:,,,/Delete_Duplicates;component/Resources/Icons/RibbonIcon16.png")),
                LargeImage = new BitmapImage(new Uri("pack://application:,,,/Delete_Duplicates;component/Resources/Icons/RibbonIcon32.png"))
            };
            panel?.AddItem(executeBtn);

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;
    }
}
