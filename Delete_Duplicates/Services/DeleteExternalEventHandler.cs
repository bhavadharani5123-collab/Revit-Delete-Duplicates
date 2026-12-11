using Autodesk.Revit.UI;
using Autodesk.Revit.DB;
using Delete_Duplicates.Models;
using System;
using System.Collections.Generic;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// External event handler for safely deleting duplicate elements from a Revit model.
    /// This runs inside the Revit API context (triggered by an ExternalEvent).
    /// </summary>
    public class DeleteExternalEventHandler : IExternalEventHandler
    {
        private DeleteService? _deleteService;
        private Document? _doc;
        private List<DuplicatePair>? _pairsToDelete;
        private Action<string>? _logCallback;

        public string GetName() => "Delete Duplicates Handler";

        /// <summary>
        /// Prepare the handler with the required data before raising the external event.
        /// </summary>
        /// <param name="doc">The Revit document.</param>
        /// <param name="pairs">Duplicate pairs identified for deletion.</param>
        /// <param name="logCallback">Callback to report progress or errors.</param>
        public void Initialize(Document doc, DeleteService deleteService, List<DuplicatePair> pairs, Action<string> logCallback)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _deleteService = deleteService ?? throw new ArgumentNullException(nameof(deleteService));
            _pairsToDelete = pairs ?? throw new ArgumentNullException(nameof(pairs));
            _logCallback = logCallback;
            // Ensure the DeleteService is initialized with the document.
            // If not already done, initialize now.
            try
            {
                // Accessing _deleteService will throw if _doc is null; ignore.
                // Assume DeleteService may already have _doc set.
                // If not, initialize.
                // (We can't check internal field, so we call Initialize defensively.)
                _deleteService.Initialize(_doc);
            }
            catch
            {
                // Ignore any exception from re-initialization.
            }
        }

        public void Execute(UIApplication app)
        {
            if (_doc == null || _deleteService == null || _pairsToDelete == null) return;
            try
            {
                _deleteService.DeleteDuplicates(_pairsToDelete, _logCallback);
            }
            catch (Exception ex)
            {
                string timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
                _logCallback?.Invoke($"[{timestamp}] Error during external delete: {ex.Message}");
            }
            finally
            {
                // Clear state to avoid accidental reuse.
                _pairsToDelete = null;
                _deleteService = null;
                _doc = null;
            }
        }
    }
}
