using System;
using System.Collections.Generic;
using Inv = Inventor;

namespace InventorFlow.Executors
{
    /// <summary>
    /// Manages Inventor SilentOperation flag and tracks documents opened during batch runs
    /// so only newly opened background documents are closed afterward.
    /// </summary>
    public sealed class InventorDocumentSession : IDisposable
    {
        private readonly Inv.Application _app;
        private readonly bool _previousSilentOperation;
        private readonly List<Inv.Document> _openedBySession = new List<Inv.Document>();
        private bool _disposed;

        public InventorDocumentSession(Inv.Application app, bool enableSilentOperation)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _previousSilentOperation = _app.SilentOperation;
            if (enableSilentOperation)
            {
                _app.SilentOperation = true;
            }
        }

        public Inv.Document GetOrOpenDocument(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
            {
                throw new ArgumentException("Đường dẫn tài liệu không được để trống.", nameof(fullPath));
            }

            // Reuse already open document without marking it for session auto-close.
            foreach (Inv.Document openDoc in _app.Documents)
            {
                if (string.Equals(openDoc.FullFileName, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    return openDoc;
                }
            }

            Inv.Document opened = _app.Documents.Open(fullPath, false);
            _openedBySession.Add(opened);
            return opened;
        }

        public void ReleaseOpenedDocuments()
        {
            for (int i = _openedBySession.Count - 1; i >= 0; i--)
            {
                Inv.Document doc = _openedBySession[i];
                try
                {
                    if (doc != null)
                    {
                        doc.Close(true);
                    }
                }
                catch
                {
                    // Document may already have been closed by user/script.
                }
            }

            _openedBySession.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ReleaseOpenedDocuments();
            try
            {
                _app.SilentOperation = _previousSilentOperation;
            }
            catch
            {
                // Ignore COM teardown errors during Inventor shutdown.
            }
        }
    }
}
