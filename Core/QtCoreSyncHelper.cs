// Derived from ImmersiveAiPen/KeyFunction/Qira — adapted for FkbDemo
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace FkbDemo.Core
{
    public class QtCoreSyncHelper : IQtCoreSyncHelper
    {
        public static readonly JobResult EmptyJobResult = new(-1, JobState.Failed, "");

        private readonly string _moduleName;

        public QtCoreSyncHelper() : this(ModuleDefinitions.QTCore) { }

        public QtCoreSyncHelper(string moduleName)
        {
            _moduleName = moduleName;
        }

        public int Abort(long jobId) => QtCoreStaticClient.Abort(jobId);

        public JobResult? SendCommandStream(string command, string sessionId, string? textData = null,
            List<BlobData>? blobs = null, string? uriJson = null, QTCoreMsgIntent? msgIntent = null)
        {
            var count = blobs?.Count ?? 0;
            Console.WriteLine($"[QtCoreSyncHelper] SendCommandStream enter command={command} sessionId={sessionId}");
            var jobId = QtCoreStaticClient.SendCommand(command, sessionId, textData, blobs, count, uriJson);
            Console.WriteLine($"[QtCoreSyncHelper] SendCommandStream returned jobId={jobId}");
            if (jobId == -1) return EmptyJobResult;

            if (msgIntent is null)
                msgIntent = new() { ModuleName = _moduleName, WinType = WinType.FullView };
            else
                msgIntent.ModuleName = _moduleName;

            BizConcurrentDict.TryAddJobId(jobId, msgIntent);
            return new JobResult(jobId, JobState.Complete, "");
        }

        public JobResult? SendCommand(string command, string sessionId, string? textData = null,
            List<BlobData>? blobs = null, int timeoutSeconds = 30, string? uriJson = null)
        {
            var count = blobs?.Count ?? 0;
            var jobId = QtCoreStaticClient.SendCommand(command, sessionId, textData, blobs, count, uriJson);
            if (jobId == -1) return EmptyJobResult;

            QTCoreMsgIntent msgIntent = new() { ModuleName = _moduleName, WinType = WinType.FullView };
            BizConcurrentDict.TryAddJobId(jobId, msgIntent);
            return GetSyncResult(jobId, timeoutSeconds);
        }

        private JobResult? GetSyncResult(long jobId, int timeoutSeconds)
        {
            if (timeoutSeconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(timeoutSeconds));

            using CancellationTokenSource cts = new();
            cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            TaskCompletionSource<JobResult>? tcs = null;
            try
            {
                var spinWait = new SpinWait();
                while (!cts.Token.IsCancellationRequested)
                {
                    tcs = BizConcurrentDict.TryGetJobTask(jobId);
                    if (tcs != null) break;
                    spinWait.SpinOnce();
                }
                cts.Token.ThrowIfCancellationRequested();
                if (tcs == null) return EmptyJobResult;

                BizConcurrentDict.TryRemoveJobTask(jobId);
                return tcs.Task.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                Console.Error.WriteLine($"[QtCoreSyncHelper] GetSyncResult timeout jobId={jobId}");
                return EmptyJobResult;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[QtCoreSyncHelper] GetSyncResult error: {ex.Message}");
                return EmptyJobResult;
            }
        }

        public static (int? StatusCode, string? StatusName) GetConnectStatus()
            => QtCoreStaticClient.GetConnectStatus();
    }
}
