using System;
using System.Linq;
using NLog;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Download
{
    public class RetryFailedImportsService : IExecute<RetryFailedImportsCommand>
    {
        private readonly ITrackedDownloadService _trackedDownloadService;
        private readonly IDownloadHistoryService _downloadHistoryService;
        private readonly ICompletedDownloadService _completedDownloadService;
        private readonly Logger _logger;

        public RetryFailedImportsService(ITrackedDownloadService trackedDownloadService,
                                         IDownloadHistoryService downloadHistoryService,
                                         ICompletedDownloadService completedDownloadService,
                                         Logger logger)
        {
            _trackedDownloadService = trackedDownloadService;
            _downloadHistoryService = downloadHistoryService;
            _completedDownloadService = completedDownloadService;
            _logger = logger;
        }

        public void Execute(RetryFailedImportsCommand message)
        {
            var trackedDownloads = _trackedDownloadService.GetTrackedDownloads();
            var failedImports = trackedDownloads.Where(td => td.State == TrackedDownloadState.ImportFailed).ToList();

            if (!failedImports.Any())
            {
                _logger.Trace("No failed imports to retry");
                return;
            }

            _logger.Debug("Found {0} failed imports to check for retry", failedImports.Count);

            foreach (var trackedDownload in failedImports)
            {
                try
                {
                    var downloadHistory = _downloadHistoryService.GetLatestDownloadHistoryItem(trackedDownload.DownloadItem.DownloadId);

                    if (downloadHistory == null)
                    {
                        _logger.Trace("No download history found for {0}, skipping retry", trackedDownload.DownloadItem.Title);
                        continue;
                    }

                    if (downloadHistory.EventType != DownloadHistoryEventType.DownloadImportIncomplete)
                    {
                        _logger.Trace("Latest event for {0} is not ImportIncomplete, skipping", trackedDownload.DownloadItem.Title);
                        continue;
                    }

                    var timeSinceFailure = DateTime.UtcNow - downloadHistory.Date;

                    if (timeSinceFailure.TotalMinutes >= 30)
                    {
                        _logger.Info("Retrying import for {0} (failed {1} minutes ago)",
                            trackedDownload.DownloadItem.Title,
                            (int)timeSinceFailure.TotalMinutes);

                        // Reset state to allow retry
                        trackedDownload.State = TrackedDownloadState.ImportPending;

                        // Attempt import again
                        _completedDownloadService.Import(trackedDownload);
                    }
                    else
                    {
                        _logger.Trace("Import for {0} failed only {1} minutes ago, waiting for 30 minute threshold",
                            trackedDownload.DownloadItem.Title,
                            (int)timeSinceFailure.TotalMinutes);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Failed to retry import for {0}", trackedDownload.DownloadItem.Title);
                }
            }
        }
    }
}
