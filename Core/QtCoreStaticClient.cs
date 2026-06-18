// Derived from ImmersiveAiPen/KeyFunction/Qira — adapted for FkbDemo
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace FkbDemo.Core
{
    internal class QtCoreStaticClient
    {
        private static readonly QuantumCoreClient _quantumClient = new();
        private static int? _statusCode;
        private static string? _statusName;
        private static readonly object _lockObj = new();

        public static event Func<long, string?, string?, ValueTask>? QTCoreResultReceivedEvent;
        public static event Action<long, string?, string>? QTCoreErrorReceivedEvent;

        private QtCoreStaticClient() { }

        static QtCoreStaticClient()
        {
            _quantumClient.QTCoreConnectionStatusEvent += OnQTCoreConnectionStatusEvent;
            _quantumClient.QTCoreResultReceived        += OnQTCoreResultReceived;
        }

        public static void Initialize()
        {
            lock (_lockObj)
            {
                if (!_quantumClient.GetQtCoreClient())
                    throw new Exception("Failed to initialize QuantumCoreClient.");
                if (!_quantumClient.Connect())
                    throw new Exception("Failed to connect to QuantumCoreClient.");
            }
        }

        public static void Connect()
        {
            if (_statusCode == 1) return;
            if (!_quantumClient.GetQtCoreClient())
                throw new Exception("Failed to initialize QuantumCoreClient.");
            if (!_quantumClient.Connect())
                throw new Exception("Failed to connect to QuantumCoreClient.");
        }

        public static (int? StatusCode, string? StatusName) GetConnectStatus()
            => (_statusCode, _statusName);

        public static long SendCommand(string command, string sessionId, string? textData = null,
            List<BlobData>? blobs = null, int binaryCount = 0, string? uriJson = null)
        {
            Connect();
            return _quantumClient.SendCommand(command, sessionId, textData, blobs, binaryCount, uriJson);
        }

        public static async Task<long> SendCommandAsync(string command, string sessionId,
            string? textData = null, List<BlobData>? blobs = null, int binaryCount = 0, string? uriJson = null)
        {
            return await Task.Run(() =>
            {
                Connect();
                return _quantumClient.SendCommand(command, sessionId, textData, blobs, binaryCount, uriJson);
            });
        }

        public static int Abort(long jobId)
            => _quantumClient.Abort(jobId);

        public static string? GetSdkSymbols()
            => _quantumClient.GetSdkSymbols();

        public static void Dispose()
        {
            lock (_lockObj)
            {
                _quantumClient.Dispose();
                QTCoreResultReceivedEvent = null;
                QTCoreErrorReceivedEvent  = null;
            }
        }

        private static void OnQTCoreConnectionStatusEvent(int statusCode, string statusName)
        {
            _statusCode = statusCode;
            _statusName = statusName;
        }

        private static void OnQTCoreResultReceived(long jobId, string? status, string data)
        {
            try
            {
                QTCoreResultReceivedEvent?.Invoke(jobId, status, data);
            }
            catch (Exception ex)
            {
                QTCoreErrorReceivedEvent?.Invoke(jobId, data, ex.Message);
            }
        }

        // -------------------------------------------------------------------------

        private class QuantumCoreClient : IDisposable
        {
            private const string DllName = "qiracore-sdk-1.5.0.dll";

            public event Action<int, string>?      QTCoreConnectionStatusEvent;
            public event Action<long, string?, string>? QTCoreResultReceived;

            private readonly ConnectionStatusDelegate _statusCallback;
            private readonly ResultDelegate           _resultCallback;

            private long         _clientHandle;
            private readonly object _clientLock = new();

            public QuantumCoreClient()
            {
                _statusCallback = InternalOnConnectionStatus;
                _resultCallback = InternalOnResult;
            }

            public bool GetQtCoreClient()
            {
                lock (_clientLock)
                {
                    if (_clientHandle != 0) return true;
                    _clientHandle = quantum_get_client();
                    return _clientHandle != 0;
                }
            }

            public bool Connect(string? configJson = null)
            {
                lock (_clientLock)
                {
                    if (_clientHandle == 0) return false;
                    int result = quantum_connect(_clientHandle, _statusCallback, _resultCallback, configJson!);
                    return result == 0;
                }
            }

            public long SendCommand(string command, string sessionId, string? textData = null,
                List<BlobData>? blobs = null, int binaryCount = 0, string? uriJson = null)
            {
                if (_clientHandle == 0) return -1;

                IntPtr   dataContainer  = IntPtr.Zero;
                IntPtr   inputData      = IntPtr.Zero;
                int      blobsCount     = blobs?.Count ?? 0;
                IntPtr[] binaryDataArray = new IntPtr[blobsCount];
                var allocatedMemoryPtrs = new System.Collections.Generic.List<IntPtr>();
                var allocatedblobPtrs   = new System.Collections.Generic.List<IntPtr>();

                try
                {
                    if (blobs != null && blobs.Count > 0)
                    {
                        int index = 0;
                        foreach (var blob in blobs)
                        {
                            IntPtr dataPtr = Marshal.AllocHGlobal(blob.UnsignedData.Length);
                            allocatedMemoryPtrs.Add(dataPtr);
                            Marshal.Copy(blob.UnsignedData, 0, dataPtr, blob.UnsignedData.Length);

                            IntPtr blobPtr = quantum_create_blob_data(blob.Mime, dataPtr, blob.UnsignedData.Length);
                            binaryDataArray[index] = blobPtr;
                            allocatedblobPtrs.Add(blobPtr);
                            index++;
                        }
                    }

                    int binaryCountResult = binaryCount == 0 ? binaryDataArray.Length : binaryCount;
                    dataContainer = quantum_create_data_container(textData!, binaryDataArray, binaryCountResult, uriJson!);
                    inputData     = quantum_create_input_data(command, sessionId, -1L, dataContainer);
                    return quantum_send_command(_clientHandle, inputData);
                }
                finally
                {
                    if (inputData      != IntPtr.Zero) quantum_free_ref(inputData);
                    if (dataContainer  != IntPtr.Zero) quantum_free_ref(dataContainer);
                    foreach (var ptr in allocatedMemoryPtrs)
                        if (ptr != IntPtr.Zero) Marshal.FreeHGlobal(ptr);
                    foreach (var ptr in allocatedblobPtrs)
                        if (ptr != IntPtr.Zero) quantum_free_ref(ptr);
                }
            }

            public int Abort(long jobId)
            {
                if (_clientHandle == 0 || jobId == -1) return -1;
                return quantum_abort(_clientHandle, jobId);
            }

            private void InternalOnConnectionStatus(int status)
            {
                string statusName = status switch
                {
                    1 => "Connected",
                    2 => "Disconnected",
                    3 => "Error",
                    4 => "Died",
                    _ => $"Unknown({status})"
                };
                QTCoreConnectionStatusEvent?.Invoke(status, statusName);
            }

            private void InternalOnResult(IntPtr outputDataPtr)
            {
                if (outputDataPtr == IntPtr.Zero) return;

                long   jobId  = 0;
                string status = string.Empty;
                try
                {
                    jobId = quantum_output_get_job_id(outputDataPtr);
                    IntPtr statusPtr = quantum_output_get_status(outputDataPtr);
                    status = Marshal.PtrToStringAnsi(statusPtr) ?? string.Empty;

                    IntPtr dataContainerPtr = quantum_output_get_data(outputDataPtr);
                    if (dataContainerPtr != IntPtr.Zero)
                    {
                        IntPtr textPtr = quantum_data_get_text(dataContainerPtr);
                        if (textPtr != IntPtr.Zero)
                        {
                            string? text = Marshal.PtrToStringUTF8(textPtr);
                            QTCoreResultReceived?.Invoke(jobId, status, text ?? "");
                            quantum_free_string(textPtr);
                        }
                        quantum_free_ref(dataContainerPtr);
                    }
                    quantum_free_string(statusPtr);
                }
                finally
                {
                    quantum_free_ref(outputDataPtr);
                }
            }

            private void Disconnect()
            {
                lock (_clientLock)
                {
                    if (_clientHandle != 0)
                        quantum_disconnect(_clientHandle);
                }
            }

            public void Dispose()
            {
                Disconnect();
                lock (_clientLock)
                {
                    if (_clientHandle != 0)
                    {
                        quantum_release_client(_clientHandle);
                        _clientHandle = 0;
                    }
                    QTCoreConnectionStatusEvent = null;
                    QTCoreResultReceived        = null;
                }
            }

            #region P/Invoke — qiracore-sdk-1.5.0.dll

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void ConnectionStatusDelegate(int status);

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void ResultDelegate(IntPtr outputDataPtr);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern IntPtr quantum_create_blob_data(
                [MarshalAs(UnmanagedType.LPStr)] string mime, IntPtr data, int dataSize);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern IntPtr quantum_create_data_container(
                [MarshalAs(UnmanagedType.LPUTF8Str)] string text,
                IntPtr[] binaryDataArray, int binaryCount,
                [MarshalAs(UnmanagedType.LPStr)] string uriJson);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern IntPtr quantum_create_input_data(
                [MarshalAs(UnmanagedType.LPStr)] string command,
                [MarshalAs(UnmanagedType.LPStr)] string sessionId,
                long jobId, IntPtr dataContainer);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern long quantum_get_client();

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern int quantum_connect(long clientId,
                ConnectionStatusDelegate onConnectionStatus, ResultDelegate onResult,
                [MarshalAs(UnmanagedType.LPStr)] string configJson);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern long quantum_send_command(long clientId, IntPtr inputData);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern int quantum_disconnect(long clientId);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern int quantum_abort(long clientId, long jobId);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern void quantum_release_client(long clientId);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern void quantum_free_string(IntPtr str);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern void quantum_free_ref(IntPtr ptr);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern long quantum_output_get_job_id(IntPtr outputData);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern IntPtr quantum_output_get_status(IntPtr outputData);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern IntPtr quantum_output_get_data(IntPtr outputData);

            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern IntPtr quantum_data_get_text(IntPtr dataContainer);

            // 1.5.0 新增 — 返回 SDK 支持的符号/命令清单
            [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
            private static extern IntPtr qiracore_sdk_symbols();

            public string? GetSdkSymbols()
            {
                IntPtr ptr = qiracore_sdk_symbols();
                if (ptr == IntPtr.Zero) return null;
                return Marshal.PtrToStringAnsi(ptr) ?? Marshal.PtrToStringUTF8(ptr);
            }

            #endregion
        }
    }
}
