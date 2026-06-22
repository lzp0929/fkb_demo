// Derived from ImmersiveAiPen/KeyFunction/Qira — adapted for FkbDemo
using System;
using System.Text.Json.Serialization;

namespace FkbDemo.Core
{
    public class BlobData
    {
        public string Mime { get; set; } = string.Empty;
        public byte[] UnsignedData { get; set; } = Array.Empty<byte>();
    }

    public class OutputData
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("contents")]
        public string? Contents { get; set; }
    }

    public class JobContents
    {
        [JsonPropertyName("jobId")]
        public int JobId { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("data")]
        public JobData? Data { get; set; }
    }

    public class JobData
    {
        [JsonPropertyName("text")]
        public string? Text { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }
    }

    public class RspData
    {
        [JsonPropertyName("sessionID")]
        public string? SessionID { get; set; }

        [JsonPropertyName("response")]
        public string? Response { get; set; }
    }

    public enum WinType
    {
        Bar,
        Chat,
        FullView,
        Camera,
        Record
    }

    public class QTCoreMsgIntent
    {
        public string? MessageId { get; set; }
        public bool IsWrapperData { get; set; } = true;
        public WinType WinType { get; set; }
        public bool IsQuery { get; set; }
        public string? ModuleName { get; set; }
    }

    public class ModuleDefinitions
    {
        public const string QTCore = "QTCore";
        public const string QTCoreStream = "QTCoreStream";
        public const string ErrorMsg = "ErrorMsg";
    }

    public class JobState
    {
        public const string InProgress = "in_progress";
        public const string Complete = "complete";
        public const string Failed = "failed";
    }

    public class QTCoreAPIs
    {
        public const string Query   = "query";
        public const string Session = "session";
        public const string Tools = "tools";

        // TODO-FKB: 确认后在此添加 FKB 命令常量
        // 例如:
        //   public const string FkbAdd    = "add_knowledge";
        //   public const string FkbSearch = "search_knowledge";
        //   public const string FkbMemory = "fkb_memory";
    }

    public class QTBrainHandler
    {
        public const string Nova_Brain = "nova";
        public const string Fkb_Memory = "fkb_memory";
        public const string Document = "document";
    }

    public class FkbOperations
    {
        public const string AddMemory = "add_memory";
        public const string GetMemory = "get_memory";
        public const string GetAllMemory = "get_all_memory";
        public const string RestoreMemory = "restore_memory";
        public const string Semantic = "semantic";                      // 语义搜索该接口未提供，后续根据接口文档补充
        // TODO-FKB: 后续根据接口文档补充其他操作，例如 search_memory、delete_memory
    }

    public class DocumentActions
    {
        public const string Add = "add";
        public const string List = "list";
        public const string FuzzySearch = "fuzzy_search";
    }

    public class ToolActions
    {
        public const string GetTools = "get_tools";
        public const string FindTools = "find_tools";
        public const string ExecuteTool = "execute_tool";
    }

    public class LLMNames
    {
        public const string OpenAI_Gpt = "gpt";
    }
}
