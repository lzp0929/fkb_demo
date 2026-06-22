// Derived from ImmersiveAiPen/KeyFunction/Qira/QiraService.cs — adapted for FkbDemo
//
// 与原 QiraService 的主要差异：
//   - 无 UI 层（去除 DispatcherQueue，OnChunk 直接在回调线程调用）
//   - 去除 Azure OpenAI 降级路径
//   - 公开 SessionId 属性供 Program.cs 轮询
//   - 保留全部 TODO-FKB 标注点

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using FkbDemo.Core;
using Microsoft.Win32;

namespace FkbDemo
{
    public sealed class FkbDemoService : IFkbClient
    {
        /// <summary>流式回调：(chunk文字, 是否结束)</summary>
        private event Action<string, bool>? OnChunk;

        public string SessionId => _sessionId;

        private string _sessionId  = string.Empty;
        private long   _activeJobId = -1;
        private bool _connectLoopStarted;
        private readonly ConcurrentDictionary<long, PendingResponse> _pendingResponses = new();
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private readonly IQtCoreSyncHelper _syncHelper;
        private readonly IQtCoreSyncHelper _streamHelper;

        public FkbDemoService()
        {
            _syncHelper   = new QtCoreSyncHelper(ModuleDefinitions.QTCore);
            _streamHelper = new QtCoreSyncHelper(ModuleDefinitions.QTCoreStream);
        }

        // 测试专用：注入 fake helper，跳过 native SDK
        internal FkbDemoService(IQtCoreSyncHelper syncHelper, IQtCoreSyncHelper streamHelper, string sessionId = "")
        {
            _syncHelper         = syncHelper;
            _streamHelper       = streamHelper;
            _sessionId          = sessionId;
            _connectLoopStarted = true;   // 防止后台连接循环启动
        }

        // -------------------------------------------------------------------------
        // Initialize + CreateSession
        // -------------------------------------------------------------------------

        private void Initialize()
        {
            if (_connectLoopStarted) return;
            _connectLoopStarted = true;
            _ = Task.Run(ConnectLoopAsync);
        }

        public async Task InitializeAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            Initialize();

            var deadline = DateTime.UtcNow.Add(timeout ?? TimeSpan.FromSeconds(30));
            while (string.IsNullOrEmpty(_sessionId) && DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(500, cancellationToken);
            }

            if (string.IsNullOrEmpty(_sessionId))
                throw new TimeoutException("Session creation timed out. Please make sure Qira is running.");
        }

        private static void TryActivateQira()
        {
            try
            {
                const string keyPath = @"Software\Lenovo\Lenovo Qira\MainSetting";
                using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
                if (key == null)
                {
                    Console.WriteLine("[FkbDemoService] Qira registry key not found, skip activation");
                    return;
                }
                key.SetValue("UIStatus", "1", RegistryValueKind.String);
                key.SetValue("UIStatusTime", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), RegistryValueKind.String);
                Console.WriteLine("[FkbDemoService] Qira UIStatus set to 1");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[FkbDemoService] TryActivateQira failed: {ex.Message}");
            }
        }

        private async Task ConnectLoopAsync()
        {
            TryActivateQira();
            try
            {
                var initTask = Task.Run(() => QtCoreStaticClient.Initialize());
                if (await Task.WhenAny(initTask, Task.Delay(TimeSpan.FromSeconds(10))) == initTask)
                    Console.WriteLine("[FkbDemoService] SDK initialized");
                else
                    Console.WriteLine("[FkbDemoService] Initialize timed out, polling for connection...");

                QtCoreStaticClient.QTCoreResultReceivedEvent += OnResultReceived;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[FkbDemoService] Initialize error: {ex.Message}");
            }

            while (string.IsNullOrEmpty(_sessionId))
            {
                await Task.Delay(2000);
                try
                {
                    var (code, name) = QtCoreSyncHelper.GetConnectStatus();
                    if (code != 1) continue;

                    Console.WriteLine($"[FkbDemoService] connected status={code} name={name}");
                    _sessionId = CreateSession();
                    if (!string.IsNullOrEmpty(_sessionId))
                        Console.WriteLine($"[FkbDemoService] session ready sessionId={_sessionId}");
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[FkbDemoService] ConnectLoop error: {ex.Message}");
                }
            }
        }

        private string CreateSession()
        {
            var bodyJson = """{"action":"create"}""";
            var result = _syncHelper.SendCommand(QTCoreAPIs.Session, "", bodyJson, timeoutSeconds: 10);
            if (result == null || result.Status == JobState.Failed)
            {
                Console.Error.WriteLine("[FkbDemoService] CreateSession failed");
                return string.Empty;
            }

            try
            {
                var rsp = JsonSerializer.Deserialize<RspData>(result.Text ?? "{}", JsonOpts);
                return rsp?.SessionID ?? string.Empty;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[FkbDemoService] CreateSession parse error: {ex.Message}");
                return string.Empty;
            }
        }

        public Task<string?> AddMemoryTextAsync(string userText, string? date = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(userText))
                throw new ArgumentException("Memory text cannot be empty.", nameof(userText));

            var requestObj = new Dictionary<string, object?>
            {
                ["handler"] = QTBrainHandler.Fkb_Memory,
                ["action"] = FkbOperations.AddMemory,
                ["userText"] = userText,
                ["model"] = "lucene_LATC-Srv",
            };
            if (!string.IsNullOrWhiteSpace(date))
                requestObj["date"] = date;

            return SendCommandAndWaitAsync(QTBrainHandler.Fkb_Memory, requestObj, blobs: null, cancellationToken);
        }

        public async Task<string?> AddMemoryImageAsync(string userText, string imagePath, string? date = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(userText))
                throw new ArgumentException("Memory text cannot be empty.", nameof(userText));
            if (string.IsNullOrWhiteSpace(imagePath))
                throw new ArgumentException("Image path cannot be empty.", nameof(imagePath));
            if (!File.Exists(imagePath))
                throw new FileNotFoundException("Image file not found.", imagePath);

            imagePath = Path.GetFullPath(imagePath);
            var imageBytes = await File.ReadAllBytesAsync(imagePath, cancellationToken);
            var imageMime = GetMimeType(imagePath, fallback: "image/jpeg");

            var requestObj = new Dictionary<string, object?>
            {
                ["handler"] = QTBrainHandler.Fkb_Memory,
                ["action"] = FkbOperations.AddMemory,
                ["userText"] = userText,
                ["model"] = "lucene_LATC-Srv",
            };
            if (!string.IsNullOrWhiteSpace(date))
                requestObj["date"] = date;

            var blobs = new List<BlobData>
            {
                new() { Mime = imageMime, UnsignedData = imageBytes }
            };

            return await SendCommandAndWaitAsync(QTBrainHandler.Fkb_Memory, requestObj, blobs, cancellationToken);
        }

        public Task<string?> RestoreMemoryAsync(string content, string bucket = "summary", string? superId = null, string? date = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(content))
                throw new ArgumentException("Memory content cannot be empty.", nameof(content));
            if (!IsValidMemoryBucket(bucket))
                throw new ArgumentException("Memory bucket must be summary, caption, or topic.", nameof(bucket));
            if (string.IsNullOrWhiteSpace(superId))
                superId = Guid.NewGuid().ToString();

            var requestObj = new Dictionary<string, object?>
            {
                ["handler"] = QTBrainHandler.Fkb_Memory,
                ["action"] = FkbOperations.RestoreMemory,
                ["content"] = content,
                ["bucket"] = bucket,
                ["superId"] = superId,
                ["model"] = "lucene_LATC-Srv",
            };
            if (!string.IsNullOrWhiteSpace(date))
                requestObj["date"] = date;

            return SendCommandAndWaitAsync(QTBrainHandler.Fkb_Memory, requestObj, blobs: null, cancellationToken);
        }

        public Task<string?> GetMemoryAsync(long[] entries, string? fields = null, CancellationToken cancellationToken = default)
        {
            if (entries == null || entries.Length == 0)
                throw new ArgumentException("At least one memory entry id is required.", nameof(entries));

            var requestObj = new Dictionary<string, object?>
            {
                ["handler"] = QTBrainHandler.Fkb_Memory,
                ["action"] = FkbOperations.GetMemory,
                ["model"] = "lucene_LATC-Srv",
                ["entries"] = entries,
            };
            if (!string.IsNullOrWhiteSpace(fields))
                requestObj["fields"] = fields;

            return SendCommandAndWaitAsync(QTBrainHandler.Fkb_Memory, requestObj, blobs: null, cancellationToken);
        }

        public Task<string?> GetAllMemoryAsync(CancellationToken cancellationToken = default)
        {
            var requestObj = new Dictionary<string, object?>
            {
                ["handler"] = QTBrainHandler.Fkb_Memory,
                ["action"] = FkbOperations.GetAllMemory,
                ["model"] = "lucene_LATC-Srv",
            };

            return SendCommandAndWaitAsync(QTBrainHandler.Fkb_Memory, requestObj, blobs: null, cancellationToken);
        }

        public Task<string?> SearchMemorySemanticAsync(string query, CancellationToken cancellationToken = default)   //该接口暂不支持
        {
            if (string.IsNullOrWhiteSpace(query))
                throw new ArgumentException("Semantic search query cannot be empty.", nameof(query));

            var requestObj = new Dictionary<string, object?>
            {
                ["handler"] = QTBrainHandler.Fkb_Memory,
                ["action"] = FkbOperations.Semantic,
                ["model"] = "lucene_LATC-Srv",
                ["query"] = query,
            };

            return SendCommandAndWaitAsync(QTBrainHandler.Fkb_Memory, requestObj, blobs: null, cancellationToken);
        }

        public Task<string?> AddDocumentPdfAsync(string pdfPath, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(pdfPath))
                throw new ArgumentException("PDF path cannot be empty.", nameof(pdfPath));
            if (!File.Exists(pdfPath))
                throw new FileNotFoundException("PDF file not found.", pdfPath);
            //if (!string.Equals(Path.GetExtension(pdfPath), ".pdf", StringComparison.OrdinalIgnoreCase))
            //    throw new ArgumentException("Only PDF files are supported by this demo.", nameof(pdfPath));

            pdfPath = Path.GetFullPath(pdfPath);
            var bodyObj = new { doc_paths = new[] { pdfPath } };
            var requestObj = new Dictionary<string, object?>
            {
                ["handle"] = QTBrainHandler.Document,
                ["action"] = DocumentActions.Add,
                ["body"] = JsonSerializer.Serialize(bodyObj, JsonOpts),
            };

            return SendCommandAndWaitAsync(QTBrainHandler.Document, requestObj, blobs: null, cancellationToken);
        }

        public Task<string?> ListDocumentsAsync(string? folderPath = null, CancellationToken cancellationToken = default)
        {
            var requestObj = new Dictionary<string, object?>
            {
                ["handle"] = QTBrainHandler.Document,
                ["action"] = DocumentActions.List,
            };

            if (!string.IsNullOrWhiteSpace(folderPath))
            {
                folderPath = Path.GetFullPath(folderPath);
                var bodyObj = new { folder_path = folderPath };
                requestObj["body"] = JsonSerializer.Serialize(bodyObj, JsonOpts);
            }

            return SendCommandAndWaitAsync(QTBrainHandler.Document, requestObj, blobs: null, cancellationToken);
        }

        public Task<string?> FuzzySearchDocumentsAsync(string substring, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(substring))
                throw new ArgumentException("Document fuzzy search substring cannot be empty.", nameof(substring));

            var bodyObj = new { substring = substring };
            var requestObj = new Dictionary<string, object?>
            {
                ["handle"] = QTBrainHandler.Document,
                ["action"] = DocumentActions.FuzzySearch,
                ["body"] = JsonSerializer.Serialize(bodyObj, JsonOpts),
            };

            return SendCommandAndWaitAsync(QTBrainHandler.Document, requestObj, blobs: null, cancellationToken);
        }

        public Task<string?> GetToolsAsync(CancellationToken cancellationToken = default)
        {
            var requestObj = new Dictionary<string, object?>
            {
                ["action"] = ToolActions.GetTools,
            };

            return SendCommandAndWaitAsync(QTCoreAPIs.Tools, requestObj, blobs: null, cancellationToken);
        }

        public Task<string?> AddKnowledgeAsync(string reason, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("Add knowledge reason cannot be empty.", nameof(reason));

            var parameters = new Dictionary<string, object?>
            {
                ["reason"] = reason,
            };

            return ExecuteToolAsync("add_knowledge", parameters, cancellationToken);
        }

        public Task<string?> SearchKnowledgeAsync(
            string query,
            int? memoriesTopK = null,
            int? chunksDocumentsTopK = null,
            string? eventTimeFrom = null,
            string? eventTimeTo = null,
            string? storageTimeFrom = null,
            string? storageTimeTo = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(query))
                throw new ArgumentException("Search knowledge query cannot be empty.", nameof(query));

            var parameters = new Dictionary<string, object?>
            {
                ["query"] = query,
            };

            if (memoriesTopK.HasValue) parameters["memoriesTopK"] = memoriesTopK.Value;
            if (chunksDocumentsTopK.HasValue) parameters["chunksDocumentsTopK"] = chunksDocumentsTopK.Value;
            if (!string.IsNullOrWhiteSpace(eventTimeFrom)) parameters["eventTimeFrom"] = eventTimeFrom;
            if (!string.IsNullOrWhiteSpace(eventTimeTo)) parameters["eventTimeTo"] = eventTimeTo;
            if (!string.IsNullOrWhiteSpace(storageTimeFrom)) parameters["storageTimeFrom"] = storageTimeFrom;
            if (!string.IsNullOrWhiteSpace(storageTimeTo)) parameters["storageTimeTo"] = storageTimeTo;

            return ExecuteToolAsync("search_knowledge", parameters, cancellationToken);
        }

        private Task<string?> ExecuteToolAsync(string toolName, Dictionary<string, object?> parameters, CancellationToken cancellationToken)
        {
            var requestObj = new Dictionary<string, object?>
            {
                ["action"] = ToolActions.ExecuteTool,
                ["toolName"] = toolName,
                ["parameters"] = parameters,
            };

            return SendCommandAndWaitAsync(QTCoreAPIs.Tools, requestObj, blobs: null, cancellationToken);
        }

        private async Task<string?> SendCommandAndWaitAsync(
            string command,
            object requestObj,
            List<BlobData>? blobs,
            CancellationToken cancellationToken,
            TimeSpan? timeout = null)
        {
            await _sendLock.WaitAsync(cancellationToken);
            try
            {
                TryActivateQira();
                if (string.IsNullOrEmpty(_sessionId))
                    throw new InvalidOperationException("SessionId is empty. Call InitializeAsync first.");

                if (_activeJobId != -1)
                {
                    Console.WriteLine($"[FkbDemoService] Aborting previous jobId={_activeJobId}");
                    _streamHelper.Abort(_activeJobId);
                    BizConcurrentDict.TryRemoveJobId(_activeJobId);
                    _pendingResponses.TryRemove(_activeJobId, out _);
                    _activeJobId = -1;
                }

                var json = JsonSerializer.Serialize(requestObj, JsonOpts);
                Console.WriteLine($"[FkbDemoService] SendCommandAndWait command={command} json={json} blobs={blobs?.Count ?? 0}");

                var result = _streamHelper.SendCommandStream(command, _sessionId, json, blobs);
                if (result == null || result.JobId == -1)
                    throw new InvalidOperationException($"Failed to send command '{command}'.");

                var pendingResponse = new PendingResponse();
                _pendingResponses[result.JobId] = pendingResponse;
                _activeJobId = result.JobId;

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(timeout ?? TimeSpan.FromSeconds(60));
                using var timeoutRegistration = timeoutCts.Token.Register(() => pendingResponse.Completion.TrySetCanceled(timeoutCts.Token));

                try
                {
                    return await pendingResponse.Completion.Task;
                }
                catch
                {
                    _pendingResponses.TryRemove(result.JobId, out _);
                    if (_activeJobId == result.JobId)
                        _activeJobId = -1;
                    throw;
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }

        // -------------------------------------------------------------------------
        // Send — 流式发送（FKB 替换入口）
        // -------------------------------------------------------------------------

        /// <summary>
        /// 发送流式请求。结果通过 OnChunk 事件回调。
        /// </summary>
        /// <param name="query">查询文字</param>
        /// <param name="imageBytes">可选图片二进制（FKB 场景通常为 null）</param>
        /// <param name="imageMime">图片 MIME 类型</param>
        /// <returns>jobId，失败返回 -1</returns>
        private long Send(string query, byte[]? imageBytes = null, string? imageMime = "image/jpeg")
        {
            TryActivateQira();
            Console.WriteLine($"[FkbDemoService] Send enter sessionId={(_sessionId.Length > 0 ? _sessionId[..Math.Min(8, _sessionId.Length)] + "…" : "(empty)")} prevJobId={_activeJobId}");

            if (string.IsNullOrEmpty(_sessionId))
            {
                Console.Error.WriteLine("[FkbDemoService] Send called but sessionId is empty");
                return -1;
            }

            if (_activeJobId != -1)
            {
                Console.WriteLine($"[FkbDemoService] Aborting previous jobId={_activeJobId}");
                _streamHelper.Abort(_activeJobId);
                BizConcurrentDict.TryRemoveJobId(_activeJobId);
                _activeJobId = -1;
            }

            // TODO-FKB [1/3]: 替换请求 JSON 体为 FKB 接口格式
            // 当前: { handler:"nova", query:"...", type:"", locale:"zh-CN" }
            // FKB 可能格式示例（待确认）:
            //   存储: { handler:"fkb", operation:"add",    content:"...", tags:[] }
            //   查询: { handler:"fkb", operation:"search", query:"...",  topK:5  }
            var requestObj = new
            {
                handler = QTBrainHandler.Nova_Brain,   // TODO-FKB [2/3]: 确认 FKB handler 名称
                query   = query,
                type    = "",
                locale  = "zh-CN",
            };
            var json = JsonSerializer.Serialize(requestObj, JsonOpts);

            List<BlobData>? blobs = null;
            if (imageBytes != null && imageBytes.Length > 0)
                blobs = new List<BlobData> { new() { Mime = imageMime ?? "image/jpeg", UnsignedData = imageBytes } };

            // TODO-FKB [3/3]: 替换命令名 "query" 为 FKB 对应命令
            // 例如: QTCoreAPIs.FkbAdd / QTCoreAPIs.FkbSearch（在 QTCoreBase.cs 中添加）
            var result = _streamHelper.SendCommandStream(QTCoreAPIs.Query, _sessionId, json, blobs);
            if (result == null || result.JobId == -1)
            {
                Console.Error.WriteLine("[FkbDemoService] Send failed to get jobId");
                return -1;
            }

            _activeJobId = result.JobId;
            Console.WriteLine($"[FkbDemoService] Send jobId={_activeJobId}");
            return _activeJobId;
        }

        // -------------------------------------------------------------------------
        // SendFkbAddMemory — FKB 记忆存储
        // -------------------------------------------------------------------------

        /// <summary>
        /// 向 FKB 写入一条记忆。
        /// 文本通过 userText 字段传入，图片通过 SDK blob 通道传入。
        /// </summary>
        private long SendFkbAddMemory(string? userText, byte[]? imageBytes = null, string? imageMime = "image/jpeg")
        {
            TryActivateQira();
            Console.WriteLine($"[FkbDemoService] SendFkbAddMemory userText={userText ?? "(null)"} imageBytes={imageBytes?.Length ?? 0} imageMime={imageMime ?? "(null)"}");

            if (string.IsNullOrEmpty(_sessionId))
            {
                Console.Error.WriteLine("[FkbDemoService] SendFkbAddMemory called but sessionId is empty");
                return -1;
            }

            if (_activeJobId != -1)
            {
                Console.WriteLine($"[FkbDemoService] Aborting previous jobId={_activeJobId}");
                _streamHelper.Abort(_activeJobId);
                BizConcurrentDict.TryRemoveJobId(_activeJobId);
                _activeJobId = -1;
            }

            var requestObj = new
            {
                handler = QTBrainHandler.Fkb_Memory,  // "fkb_memory"
                action = FkbOperations.AddMemory,    // "add_memory"
                userText = userText,
                model = "lucene_LATC-Srv",
            };
            var json = JsonSerializer.Serialize(requestObj, JsonOpts);
            Console.WriteLine($"[FkbDemoService] SendFkbAddMemory json={json}");

            List<BlobData>? blobs = null;
            if (imageBytes != null && imageBytes.Length > 0)
            {
                blobs = new List<BlobData>
                {
                    new() { Mime = imageMime ?? "image/jpeg", UnsignedData = imageBytes }
                };
            }

            var result = _streamHelper.SendCommandStream(QTBrainHandler.Fkb_Memory, _sessionId, json, blobs);
            if (result == null || result.JobId == -1)
            {
                Console.Error.WriteLine("[FkbDemoService] SendFkbAddMemory failed to get jobId");
                return -1;
            }

            _activeJobId = result.JobId;
            Console.WriteLine($"[FkbDemoService] SendFkbAddMemory jobId={_activeJobId}");
            return _activeJobId;
        }

        // -------------------------------------------------------------------------
        // SendFkbAddMemoryImagePath — FKB 图片路径存储测试
        // -------------------------------------------------------------------------

        /// <summary>
        /// 测试 FKB add_memory 是否支持直接通过图片路径传入；不发送 SDK blob。
        /// </summary>
        private long SendFkbAddMemoryImagePath(string imagePath, string fileType, string? userText = null)
        {
            TryActivateQira();
            Console.WriteLine($"[FkbDemoService] SendFkbAddMemoryImagePath path={imagePath} fileType={fileType} userText={userText ?? "(null)"}");

            if (string.IsNullOrEmpty(_sessionId))
            {
                Console.Error.WriteLine("[FkbDemoService] SendFkbAddMemoryImagePath called but sessionId is empty");
                return -1;
            }

            if (string.IsNullOrWhiteSpace(imagePath))
            {
                Console.Error.WriteLine("[FkbDemoService] SendFkbAddMemoryImagePath called but imagePath is empty");
                return -1;
            }

            if (_activeJobId != -1)
            {
                Console.WriteLine($"[FkbDemoService] Aborting previous jobId={_activeJobId}");
                _streamHelper.Abort(_activeJobId);
                BizConcurrentDict.TryRemoveJobId(_activeJobId);
                _activeJobId = -1;
            }

            var requestObj = new
            {
                handler = QTBrainHandler.Fkb_Memory,  // "fkb_memory"
                action = FkbOperations.AddMemory,    // "add_memory"
                model = "lucene_LATC-Srv",
                userText = userText,
                path = imagePath,
                fileType = fileType,
            };
            var json = JsonSerializer.Serialize(requestObj, JsonOpts);
            Console.WriteLine($"[FkbDemoService] SendFkbAddMemoryImagePath json={json}");

            var result = _streamHelper.SendCommandStream(QTBrainHandler.Fkb_Memory, _sessionId, json);
            if (result == null || result.JobId == -1)
            {
                Console.Error.WriteLine("[FkbDemoService] SendFkbAddMemoryImagePath failed to get jobId");
                return -1;
            }

            _activeJobId = result.JobId;
            Console.WriteLine($"[FkbDemoService] SendFkbAddMemoryImagePath jobId={_activeJobId}");
            return _activeJobId;
        }

        // -------------------------------------------------------------------------
        // SendFkbGetMemory — FKB 记忆读取
        // -------------------------------------------------------------------------

        /// <summary>
        /// 根据 entries 数组读取 FKB 记忆。
        /// </summary>
        private long SendFkbGetMemory(int[] entries)
        {
            TryActivateQira();
            Console.WriteLine($"[FkbDemoService] SendFkbGetMemory entries=[{string.Join(",", entries)}]");

            if (string.IsNullOrEmpty(_sessionId))
            {
                Console.Error.WriteLine("[FkbDemoService] SendFkbGetMemory called but sessionId is empty");
                return -1;
            }

            if (entries.Length == 0)
            {
                Console.Error.WriteLine("[FkbDemoService] SendFkbGetMemory called but entries is empty");
                return -1;
            }

            if (_activeJobId != -1)
            {
                Console.WriteLine($"[FkbDemoService] Aborting previous jobId={_activeJobId}");
                _streamHelper.Abort(_activeJobId);
                BizConcurrentDict.TryRemoveJobId(_activeJobId);
                _activeJobId = -1;
            }

            var requestObj = new
            {
                handler = QTBrainHandler.Fkb_Memory,  // "fkb_memory"
                action = FkbOperations.GetMemory,    // "get_memory"
                model = "lucene_LATC-Srv",
                entries = entries,
            };
            var json = JsonSerializer.Serialize(requestObj, JsonOpts);
            Console.WriteLine($"[FkbDemoService] SendFkbGetMemory json={json}");

            var result = _streamHelper.SendCommandStream(QTBrainHandler.Fkb_Memory, _sessionId, json);
            if (result == null || result.JobId == -1)
            {
                Console.Error.WriteLine("[FkbDemoService] SendFkbGetMemory failed to get jobId");
                return -1;
            }

            _activeJobId = result.JobId;
            Console.WriteLine($"[FkbDemoService] SendFkbGetMemory jobId={_activeJobId}");
            return _activeJobId;
        }

        // -------------------------------------------------------------------------
        // SendDocumentAdd — DocumentHandler add 测试
        // -------------------------------------------------------------------------

        /// <summary>
        /// 测试 DocumentHandler 的 add 接口。当前只放入已知的 handle/action 参数。
        /// </summary>
        private long SendDocumentAdd(
            string handle = QTBrainHandler.Document,
            string action = DocumentActions.Add,
            string? path = null,
            string? fileType = null)
        {
            TryActivateQira();
            Console.WriteLine($"[FkbDemoService] SendDocumentAdd handle={handle} action={action} path={path ?? "(null)"} fileType={fileType ?? "(null)"}");

            if (string.IsNullOrEmpty(_sessionId))
            {
                Console.Error.WriteLine("[FkbDemoService] SendDocumentAdd called but sessionId is empty");
                return -1;
            }

            if (string.IsNullOrWhiteSpace(handle))
            {
                Console.Error.WriteLine("[FkbDemoService] SendDocumentAdd called but handle is empty");
                return -1;
            }

            if (_activeJobId != -1)
            {
                Console.WriteLine($"[FkbDemoService] Aborting previous jobId={_activeJobId}");
                _streamHelper.Abort(_activeJobId);
                BizConcurrentDict.TryRemoveJobId(_activeJobId);
                _activeJobId = -1;
            }

            var bodyObj = new
            {
                doc_paths = string.IsNullOrWhiteSpace(path) ? Array.Empty<string>() : new[] { path },
            };

            var requestObj = new
            {
                handle = handle,
                action = action,
                body = JsonSerializer.Serialize(bodyObj, JsonOpts),
            };
            var json = JsonSerializer.Serialize(requestObj, JsonOpts);
            Console.WriteLine($"[FkbDemoService] SendDocumentAdd json={json}");

            var result = _streamHelper.SendCommandStream(handle, _sessionId, json);
            if (result == null || result.JobId == -1)
            {
                Console.Error.WriteLine("[FkbDemoService] SendDocumentAdd failed to get jobId");
                return -1;
            }

            _activeJobId = result.JobId;
            Console.WriteLine($"[FkbDemoService] SendDocumentAdd jobId={_activeJobId}");
            return _activeJobId;
        }

        // -------------------------------------------------------------------------
        // SendDocumentList — DocumentHandler list 测试
        // -------------------------------------------------------------------------

        /// <summary>
        /// 测试 DocumentHandler 的 list 接口。
        /// </summary>
        private long SendDocumentList(string handle = QTBrainHandler.Document)
        {
            TryActivateQira();
            Console.WriteLine($"[FkbDemoService] SendDocumentList handle={handle}");

            if (string.IsNullOrEmpty(_sessionId))
            {
                Console.Error.WriteLine("[FkbDemoService] SendDocumentList called but sessionId is empty");
                return -1;
            }

            if (string.IsNullOrWhiteSpace(handle))
            {
                Console.Error.WriteLine("[FkbDemoService] SendDocumentList called but handle is empty");
                return -1;
            }

            if (_activeJobId != -1)
            {
                Console.WriteLine($"[FkbDemoService] Aborting previous jobId={_activeJobId}");
                _streamHelper.Abort(_activeJobId);
                BizConcurrentDict.TryRemoveJobId(_activeJobId);
                _activeJobId = -1;
            }

            var requestObj = new
            {
                handle = handle,
                action = DocumentActions.List,
            };
            var json = JsonSerializer.Serialize(requestObj, JsonOpts);
            Console.WriteLine($"[FkbDemoService] SendDocumentList json={json}");

            var result = _streamHelper.SendCommandStream(handle, _sessionId, json);
            if (result == null || result.JobId == -1)
            {
                Console.Error.WriteLine("[FkbDemoService] SendDocumentList failed to get jobId");
                return -1;
            }

            _activeJobId = result.JobId;
            Console.WriteLine($"[FkbDemoService] SendDocumentList jobId={_activeJobId}");
            return _activeJobId;
        }

        private void Abort(long jobId)
        {
            _streamHelper.Abort(jobId);
            BizConcurrentDict.TryRemoveJobId(jobId);
            if (_activeJobId == jobId) _activeJobId = -1;
        }

        // -------------------------------------------------------------------------
        // Internal: Native SDK callback
        // -------------------------------------------------------------------------

        private async ValueTask OnResultReceived(long jobId, string? status, string? data)
        {
            // 原始回调日志 — 无论哪个 job 都打印，便于调试 FKB 响应格式
            Console.WriteLine($"[RAW] jobId={jobId} status={status} data={data ?? "(null)"}");

            // 竞态保护：SendCommand 可能在回调触发后才调用 TryAddJobId
            var intent = BizConcurrentDict.TryGetJobId(jobId);
            if (intent == null)
            {
                await Task.Delay(150);
                intent = BizConcurrentDict.TryGetJobId(jobId);
            }

            // 同步请求（如 CreateSession）
            if (intent != null && intent.ModuleName == ModuleDefinitions.QTCore)
            {
                if (status == JobState.Complete || status == JobState.Failed)
                {
                    var tcs = new TaskCompletionSource<JobResult>();
                    tcs.SetResult(new JobResult(jobId, status, data));
                    BizConcurrentDict.TryAddJobTask(jobId, tcs);
                    BizConcurrentDict.TryRemoveJobId(jobId);
                }
                return;
            }

            // 流式/直接返回请求
            if (jobId == _activeJobId || _pendingResponses.ContainsKey(jobId))
            {
                bool isDone = status == JobState.Complete || status == JobState.Failed;

                // TODO-FKB (可选): 若 FKB 返回格式与 { "type":"text","response":"..." } 不同，修改此处
                var text = ParseChunkText(data);

                if (_pendingResponses.TryGetValue(jobId, out var pendingResponse))
                {
                    if (!string.IsNullOrEmpty(text))
                        pendingResponse.Buffer.Append(text);

                    if (isDone)
                    {
                        string fullText = pendingResponse.Buffer.ToString();
                        pendingResponse.Completion.TrySetResult(string.IsNullOrWhiteSpace(fullText) ? data : fullText);
                        _pendingResponses.TryRemove(jobId, out _);
                    }
                }

                // 直接调用（Console 无 UI 线程需要 dispatch）
                if (text != null || isDone)
                    OnChunk?.Invoke(text ?? string.Empty, isDone);

                if (isDone)
                {
                    _activeJobId = -1;
                    BizConcurrentDict.TryRemoveJobId(jobId);
                }
            }
        }

        private static string? ParseChunkText(string? data)
        {
            if (string.IsNullOrEmpty(data)) return null;
            try
            {
                var dto = JsonSerializer.Deserialize<QiraChunkDto>(data, JsonOpts);
                if (dto?.Type != "text") return null;
                return string.IsNullOrEmpty(dto.Response) ? null : dto.Response;
            }
            catch
            {
                return null;
            }
        }

        private static string GetMimeType(string path, string fallback)
        {
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".bmp" => "image/bmp",
                ".gif" => "image/gif",
                _ => fallback,
            };
        }

        private static bool IsValidMemoryBucket(string bucket)
        {
            return bucket.Equals("summary", StringComparison.OrdinalIgnoreCase)
                || bucket.Equals("caption", StringComparison.OrdinalIgnoreCase)
                || bucket.Equals("topic", StringComparison.OrdinalIgnoreCase);
        }

        private sealed class PendingResponse
        {
            public StringBuilder Buffer { get; } = new();
            public TaskCompletionSource<string?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        private sealed class QiraChunkDto
        {
            [JsonPropertyName("type")]     public string? Type     { get; init; }
            [JsonPropertyName("response")] public string? Response { get; init; }
        }
    }
}
