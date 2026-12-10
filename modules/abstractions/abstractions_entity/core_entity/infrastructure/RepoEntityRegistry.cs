namespace JoinCode.Abstractions.Entity;

public sealed class RepoEntityRegistry : MapRegistry<ObjectId, RepoEntity> {
    internal void Add(ObjectId id, RepoEntity repo) => AddCore(id, repo);
    internal bool Remove(ObjectId id) => RemoveCore(id);
}
