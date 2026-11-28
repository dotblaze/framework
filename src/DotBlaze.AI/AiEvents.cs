using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

// Agent lifecycle. Agent is the agent's full type name; InvocationId correlates the events of one prompt.
public sealed record PromptingAgent(Guid InvocationId, string Agent, string Prompt, AiOptions? Options);
public sealed record AgentPrompted(Guid InvocationId, string Agent, string Prompt, AgentResponse Response);
public sealed record StreamingAgent(Guid InvocationId, string Agent, string Prompt, AiOptions? Options);
public sealed record AgentStreamed(Guid InvocationId, string Agent, string Prompt, AgentResponse Response);
public sealed record InvokingTool(Guid InvocationId, string Agent, string Tool, IReadOnlyDictionary<string, object?> Arguments);
public sealed record ToolInvoked(Guid InvocationId, string Agent, string Tool, IReadOnlyDictionary<string, object?> Arguments, object? Result);

// Media and retrieval generation through the fluent builders and Ai.Generate.
public sealed record GeneratingImage(Guid InvocationId, GenerateImages Request);
public sealed record ImageGenerated(Guid InvocationId, GenerateImages Request, AiResult<IReadOnlyList<GeneratedImage>> Response);
public sealed record GeneratingAudio(Guid InvocationId, GenerateSpeech Request);
public sealed record AudioGenerated(Guid InvocationId, GenerateSpeech Request, AiResult<byte[]> Response);
public sealed record GeneratingTranscription(Guid InvocationId, AiRequest Request);
public sealed record TranscriptionGenerated(Guid InvocationId, AiRequest Request, object Response);
public sealed record GeneratingEmbeddings(Guid InvocationId, GenerateEmbeddings Request);
public sealed record EmbeddingsGenerated(Guid InvocationId, GenerateEmbeddings Request, AiResult<IReadOnlyList<float[]>> Response);
public sealed record RerankingDocuments(Guid InvocationId, RerankDocuments Request);
public sealed record Reranked(Guid InvocationId, RerankDocuments Request, AiResult<IReadOnlyList<RankedDocument>> Response);
public sealed record StoringFile(Guid InvocationId, UploadAiFile Request);
public sealed record FileStored(Guid InvocationId, UploadAiFile Request, AiResult<AiFile> Response);
public sealed record CreatingStore(Guid InvocationId, CreateVectorStore Request);
public sealed record StoreCreated(Guid InvocationId, CreateVectorStore Request, AiResult<AiVectorStore> Response);

internal static class AiEvents
{
    /// <summary>Dispatches through DotBlaze's event dispatcher (or its fake); a no-op outside an application scope.</summary>
    internal static Task Dispatch(object e)
    {
        IEventDispatcher dispatcher;
        try { dispatcher = Facade.Resolve<IEventDispatcher>(); }
        catch (InvalidOperationException) { return Task.CompletedTask; }
        return dispatcher.Dispatch(e);
    }

    internal static object? Before(Guid id, AiRequest request) => request switch
    {
        GenerateImages r => new GeneratingImage(id, r),
        GenerateSpeech r => new GeneratingAudio(id, r),
        TranscribeAudio or TranscribeSpeakers => new GeneratingTranscription(id, request),
        GenerateEmbeddings r => new GeneratingEmbeddings(id, r),
        RerankDocuments r => new RerankingDocuments(id, r),
        UploadAiFile r => new StoringFile(id, r),
        CreateVectorStore r => new CreatingStore(id, r),
        _ => null,
    };

    internal static object? After(Guid id, AiRequest request, object response) => (request, response) switch
    {
        (GenerateImages r, AiResult<IReadOnlyList<GeneratedImage>> v) => new ImageGenerated(id, r, v),
        (GenerateSpeech r, AiResult<byte[]> v) => new AudioGenerated(id, r, v),
        (TranscribeAudio or TranscribeSpeakers, _) => new TranscriptionGenerated(id, request, response),
        (GenerateEmbeddings r, AiResult<IReadOnlyList<float[]>> v) => new EmbeddingsGenerated(id, r, v),
        (RerankDocuments r, AiResult<IReadOnlyList<RankedDocument>> v) => new Reranked(id, r, v),
        (UploadAiFile r, AiResult<AiFile> v) => new FileStored(id, r, v),
        (CreateVectorStore r, AiResult<AiVectorStore> v) => new StoreCreated(id, r, v),
        _ => null,
    };

    internal static IReadOnlyDictionary<string, object?> Arguments(AIFunctionArguments? arguments) =>
        arguments is null ? new Dictionary<string, object?>() : new Dictionary<string, object?>(arguments);
}
