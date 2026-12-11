using Autodesk.Revit.UI;
using Delete_Duplicates.Models;
using Delete_Duplicates.ViewModels;
using System.Windows;
using System.Windows.Controls;

namespace Delete_Duplicates.Views
{
    public partial class DuplicateScannerWindow : Window
    {
        private readonly DuplicateScannerViewModel _vm;

        public DuplicateScannerWindow(UIApplication uiApp)
        {
            InitializeComponent();
            _vm = new DuplicateScannerViewModel(uiApp, Dispatcher);
            DataContext = _vm;

            // Auto-scroll log to bottom on new entries
            _vm.LogMessages.CollectionChanged += (_, _) =>
            {
                if (LogScroller != null)
                {
                    LogScroller.ScrollToBottom();
                }
            };
        }

        // Tolerance button handlers (update VM and highlight active button)
        private void OnStrictClick(object sender, RoutedEventArgs e)
        {
            _vm.ToleranceMode = ToleranceMode.Strict;
            HighlightToleranceButton(sender as System.Windows.Controls.Button);
        }

        private void OnDefaultClick(object sender, RoutedEventArgs e)
        {
            _vm.ToleranceMode = ToleranceMode.Default;
            HighlightToleranceButton(sender as System.Windows.Controls.Button);
        }

        private void OnLooseClick(object sender, RoutedEventArgs e)
        {
            _vm.ToleranceMode = ToleranceMode.Loose;
            HighlightToleranceButton(sender as System.Windows.Controls.Button);
        }

        private void HighlightToleranceButton(System.Windows.Controls.Button? clicked)
        {
            if (clicked == null) return;
            // Visual feedback is driven by VM binding; no extra code needed here.
        }
    }
}
