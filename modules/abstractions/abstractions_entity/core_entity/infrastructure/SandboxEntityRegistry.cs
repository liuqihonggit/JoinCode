namespace JoinCode.Abstractions.Entity;

public sealed class SandboxEntityRegistry : MapRegistry<ObjectId, SandboxEntity> {
    internal void Add(ObjectId id, SandboxEntity sandbox) => AddCore(id, sandbox);
    internal bool Remove(ObjectId id) => RemoveCore(id);
}
