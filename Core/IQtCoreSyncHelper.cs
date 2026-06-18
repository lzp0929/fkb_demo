using System.Collections.Generic;

namespace FkbDemo.Core
{
    public interface IQtCoreSyncHelper
    {
        JobResult? SendCommandStream(string command, string sessionId, string? textData = null,
            List<BlobData>? blobs = null, string? uriJson = null, QTCoreMsgIntent? msgIntent = null);

        JobResult? SendCommand(string command, string sessionId, string? textData = null,
            List<BlobData>? blobs = null, int timeoutSeconds = 30, string? uriJson = null);

        int Abort(long jobId);
    }
}
