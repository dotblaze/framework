namespace DotBlaze.ArtificialIntelligence;

public static class Stores
{
    public static async Task<Store> Create(string name, string? provider = null, IReadOnlyList<string>? fileIds = null, CancellationToken cancellationToken = default) =>
        new(await Ai.Generate(new CreateVectorStore(name, fileIds), new(provider), cancellationToken));
    public static async Task<Store> Get(string id, string? provider = null, CancellationToken cancellationToken = default) =>
        new(await Ai.Generate(new GetVectorStore(id), new(provider), cancellationToken));
    public static async Task<bool> Delete(string id, string? provider = null, CancellationToken cancellationToken = default) =>
        (await Ai.Generate(new DeleteVectorStore(id), new(provider), cancellationToken)).Value;
    public static AiFake Fake()
    {
        Files.Fake();
        return AiFakes.Install("vector_stores");
    }
    public static void AssertCreated(string name) => AiFakes.AssertGenerated<CreateVectorStore>("vector_stores", r => r.Name == name);
    public static void AssertNotCreated(string name) => AiFakes.AssertNotGenerated<CreateVectorStore>("vector_stores", r => r.Name == name);
    public static void AssertNothingCreated() => AiFakes.AssertNotGenerated<CreateVectorStore>("vector_stores", null);
    public static void AssertDeleted(string id) => AiFakes.AssertGenerated<DeleteVectorStore>("vector_stores", r => r.Id == id);
    public static void AssertNotDeleted(string id) => AiFakes.AssertNotGenerated<DeleteVectorStore>("vector_stores", r => r.Id == id);
}

public sealed record Store : AiResult<AiVectorStore>
{
    public Store(AiResult<AiVectorStore> response) : base(response.Value, response.Provider, response.Model, response.Usage) { }
    public string Id => Value.Id;
    public string Name => Value.Name;
    public string Status => Value.Status;
    public bool Ready => Status == "completed";
    public Task<bool> Delete(CancellationToken cancellationToken = default) => Stores.Delete(Id, Provider, cancellationToken);
    public async Task<VectorStoreFile> Add(string fileId, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, object>? attributes = null) =>
        (await Ai.Generate(new AddVectorStoreFile(Id, fileId) { Attributes = attributes }, new(Provider), cancellationToken)).Value;
    public async Task<VectorStoreFile> Add(PendingFile file, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, object>? attributes = null) =>
        await Add((await file.Put(Provider, cancellationToken)).Id, cancellationToken, attributes);
    public Task<VectorStoreFile> Add(FileReference file, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, object>? attributes = null) =>
        Add(file.Id, cancellationToken, attributes);
    public async Task<bool> Remove(string fileId, bool deleteFile = false, CancellationToken cancellationToken = default)
    {
        var removed = (await Ai.Generate(new RemoveVectorStoreFile(Id, fileId), new(Provider), cancellationToken)).Value;
        if (removed && deleteFile) await Files.Document.FromId(fileId).Delete(Provider, cancellationToken);
        return removed;
    }
    public async Task<IReadOnlyList<VectorSearchResult>> Search(string query, int limit = 10, CancellationToken cancellationToken = default, VectorSearchFilter? filter = null) =>
        (await Ai.Generate(new SearchVectorStore(Id, query, limit) { Filter = filter }, new(Provider), cancellationToken)).Value;

    public void AssertAdded(string fileId) => AiFakes.AssertGenerated<AddVectorStoreFile>("vector_stores", r => r.StoreId == Id && r.FileId == fileId);
    public void AssertNotAdded(string fileId) => AiFakes.AssertNotGenerated<AddVectorStoreFile>("vector_stores", r => r.StoreId == Id && r.FileId == fileId);
    public void AssertRemoved(string fileId) => AiFakes.AssertGenerated<RemoveVectorStoreFile>("vector_stores", r => r.StoreId == Id && r.FileId == fileId);
    public void AssertNotRemoved(string fileId) => AiFakes.AssertNotGenerated<RemoveVectorStoreFile>("vector_stores", r => r.StoreId == Id && r.FileId == fileId);
}
