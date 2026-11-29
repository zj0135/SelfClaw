using Microsoft.Extensions.AI;

namespace SelfClaw.AgentCore.Runtime.Implementations;

internal static class AgentContentSnapshot
{
    internal static AIContent Copy(AIContent source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.GetType().Assembly != typeof(AIContent).Assembly)
            throw Unsupported(source);
        var copy = CopyPayload(source);
        copy.Annotations = source.Annotations?.Select(CopyAnnotation).ToList();
        // Opaque provider objects are borrowed without inspecting or serializing them.
        copy.RawRepresentation = source.RawRepresentation;
        copy.AdditionalProperties = AgentSnapshot.Properties(source.AdditionalProperties);
        return copy;
    }

    private static AIContent CopyPayload(AIContent source) => source switch
    {
        TextContent text => new TextContent(text.Text),
        TextReasoningContent reasoning => new TextReasoningContent(reasoning.Text) { ProtectedData = reasoning.ProtectedData },
        DataContent data => new DataContent(data.Data.ToArray(), data.MediaType) { Name = data.Name },
        UriContent uri => new UriContent(uri.Uri, uri.MediaType),
        FunctionCallContent call => new FunctionCallContent(call.CallId, call.Name,
            call.Arguments?.ToDictionary(pair => pair.Key, pair => AgentSnapshot.Value(pair.Value)))
            { Exception = call.Exception, InformationalOnly = call.InformationalOnly },
        FunctionResultContent result => new FunctionResultContent(result.CallId, AgentSnapshot.Value(result.Result))
            { Exception = result.Exception },
        ErrorContent error => new ErrorContent(error.Message) { ErrorCode = error.ErrorCode, Details = error.Details },
        UsageContent usage => new UsageContent(AgentSnapshot.Usage(usage.Details) ?? new UsageDetails()),
        HostedFileContent file => CopyFile(file),
        HostedVectorStoreContent store => new HostedVectorStoreContent(store.VectorStoreId),
        CodeInterpreterToolCallContent call => new CodeInterpreterToolCallContent(call.CallId)
            { Inputs = call.Inputs?.Select(Copy).ToList() },
        CodeInterpreterToolResultContent result => new CodeInterpreterToolResultContent(result.CallId)
            { Outputs = result.Outputs?.Select(Copy).ToList() },
        ImageGenerationToolCallContent call => new ImageGenerationToolCallContent(call.CallId),
        ImageGenerationToolResultContent result => new ImageGenerationToolResultContent(result.CallId)
            { Outputs = result.Outputs?.Select(Copy).ToList() },
        McpServerToolCallContent call => new McpServerToolCallContent(call.CallId, call.Name, call.ServerName)
            { Arguments = call.Arguments?.ToDictionary(pair => pair.Key, pair => AgentSnapshot.Value(pair.Value)) },
        McpServerToolResultContent result => new McpServerToolResultContent(result.CallId)
            { Outputs = result.Outputs?.Select(Copy).ToList() },
        WebSearchToolCallContent call => new WebSearchToolCallContent(call.CallId) { Queries = call.Queries?.ToList() },
        WebSearchToolResultContent result => new WebSearchToolResultContent(result.CallId)
            { Outputs = result.Outputs?.Select(Copy).ToList() },
        ToolApprovalRequestContent request => CopyApprovalRequest(request),
        ToolApprovalResponseContent response => new ToolApprovalResponseContent(response.RequestId, response.Approved,
            (ToolCallContent)Copy(response.ToolCall)) { Reason = response.Reason },
        ToolCallContent call when source.GetType() == typeof(ToolCallContent) => new ToolCallContent(call.CallId),
        ToolResultContent result when source.GetType() == typeof(ToolResultContent) => new ToolResultContent(result.CallId),
        _ when source.GetType() == typeof(AIContent) => new AIContent(),
        _ => throw Unsupported(source)
    };

    // The pinned SDK exposes these payload fields as experimental; omitting them would change replay semantics.
#pragma warning disable MEAI001
    private static HostedFileContent CopyFile(HostedFileContent source) => new(source.FileId)
    {
        MediaType = source.MediaType, Name = source.Name, SizeInBytes = source.SizeInBytes,
        CreatedAt = source.CreatedAt, Purpose = source.Purpose, Scope = source.Scope
    };

    private static ToolApprovalRequestContent CopyApprovalRequest(ToolApprovalRequestContent source) =>
        new(source.RequestId, (ToolCallContent)Copy(source.ToolCall)) { RequiresConfirmation = source.RequiresConfirmation };
#pragma warning restore MEAI001

    private static AIAnnotation CopyAnnotation(AIAnnotation source)
    {
        AIAnnotation copy = source switch
        {
            CitationAnnotation citation when source.GetType() == typeof(CitationAnnotation) => new CitationAnnotation
            {
                Title = citation.Title, Url = citation.Url, FileId = citation.FileId,
                ToolName = citation.ToolName, Snippet = citation.Snippet
            },
            _ when source.GetType() == typeof(AIAnnotation) => new AIAnnotation(),
            _ => throw Unsupported(source)
        };
        copy.AnnotatedRegions = source.AnnotatedRegions?.Select(CopyRegion).ToList();
        copy.RawRepresentation = source.RawRepresentation;
        copy.AdditionalProperties = AgentSnapshot.Properties(source.AdditionalProperties);
        return copy;
    }

    private static AnnotatedRegion CopyRegion(AnnotatedRegion source) => source switch
    {
        TextSpanAnnotatedRegion span => new TextSpanAnnotatedRegion { StartIndex = span.StartIndex, EndIndex = span.EndIndex },
        _ when source.GetType() == typeof(AnnotatedRegion) => new AnnotatedRegion(),
        _ => throw Unsupported(source)
    };

    private static NotSupportedException Unsupported(object source) =>
        new($"Unsupported snapshot type '{source.GetType().FullName}'. Adapt it to supported M.E.AI content in the host or client adapter.");
}
