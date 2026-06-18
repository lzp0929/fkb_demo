// Derived from ImmersiveAiPen/KeyFunction/Qira — adapted for FkbDemo
using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace FkbDemo.Core
{
    public class BizConcurrentDict
    {
        private static readonly ConcurrentDictionary<long, TaskCompletionSource<JobResult>> JobTaskDict = new();
        private static readonly ConcurrentDictionary<long, QTCoreMsgIntent> JobIdDict = new();

        public static bool TryAddJobTask(long key, TaskCompletionSource<JobResult> tcs)
            => JobTaskDict.TryAdd(key, tcs);

        public static TaskCompletionSource<JobResult>? TryGetJobTask(long key)
        {
            JobTaskDict.TryGetValue(key, out var tcs);
            return tcs;
        }

        public static bool TryRemoveJobTask(long key)
            => JobTaskDict.TryRemove(key, out _);

        public static bool TryAddJobId(long key, QTCoreMsgIntent msgIntent)
            => JobIdDict.TryAdd(key, msgIntent);

        public static QTCoreMsgIntent? TryGetJobId(long key)
        {
            JobIdDict.TryGetValue(key, out var msgIntent);
            return msgIntent;
        }

        public static bool TryRemoveJobId(long key)
            => JobIdDict.TryRemove(key, out _);
    }

    public record JobResult(long JobId, string? Status, string? Text);
}
