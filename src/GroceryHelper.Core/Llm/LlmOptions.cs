namespace GroceryHelper.Core.Llm;

public sealed class LlmOptions
{
    /// <summary>Full chat-completions URL. Empty means the LLM is disabled.</summary>
    public string Url { get; set; } = "";

    public string ApiKey { get; set; } = "";

    /// <summary>Model name for compatible APIs; leave empty for Azure OpenAI deployments.</summary>
    public string Model { get; set; } = "";

    /// <summary>Authorization (Bearer) or a provider-specific header such as api-key.</summary>
    public string ApiKeyHeader { get; set; } = "Authorization";
}
