namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// <see cref="IFileSystemWatcher"/> 事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// <para>
/// 旧事件契约仍保留 <c>event</c> 声明以兼容现有调用方；本类集中把订阅语法收敛到唯一适配点，
/// 消费方一律使用 <c>using var token = watcher.SubscribeXxx(handler);</c>，禁止直接 <c>+= / -=</c>。
/// 待所有实现方迁移到字段 + Set/Subscribe 后，本适配类与事件声明一起删除。
/// </para>
/// </summary>
public static class FileSystemWatcherSubscriptions {

    /// <summary>订阅原始文件变更事件。</summary>
    public static IDisposable SubscribeChanged(this IFileSystemWatcher watcher, EventHandler<FileChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：旧 IFileSystemWatcher 事件无法立即删除，由本类统一桥接 token
        watcher.Changed += handler;
        return new Unsubscriber(() => watcher.Changed -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅原始文件创建事件。</summary>
    public static IDisposable SubscribeCreated(this IFileSystemWatcher watcher, EventHandler<FileChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        watcher.Created += handler;
        return new Unsubscriber(() => watcher.Created -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅原始文件删除事件。</summary>
    public static IDisposable SubscribeDeleted(this IFileSystemWatcher watcher, EventHandler<FileChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        watcher.Deleted += handler;
        return new Unsubscriber(() => watcher.Deleted -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅原始文件重命名事件。</summary>
    public static IDisposable SubscribeRenamed(this IFileSystemWatcher watcher, EventHandler<FileRenamedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        watcher.Renamed += handler;
        return new Unsubscriber(() => watcher.Renamed -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅防抖后的文件变更事件。</summary>
    public static IDisposable SubscribeDebouncedChanged(this IFileSystemWatcher watcher, EventHandler<FileChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        watcher.DebouncedChanged += handler;
        return new Unsubscriber(() => watcher.DebouncedChanged -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅防抖后的文件创建事件。</summary>
    public static IDisposable SubscribeDebouncedCreated(this IFileSystemWatcher watcher, EventHandler<FileChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        watcher.DebouncedCreated += handler;
        return new Unsubscriber(() => watcher.DebouncedCreated -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅防抖后的文件删除事件。</summary>
    public static IDisposable SubscribeDebouncedDeleted(this IFileSystemWatcher watcher, EventHandler<FileChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        watcher.DebouncedDeleted += handler;
        return new Unsubscriber(() => watcher.DebouncedDeleted -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅防抖后的文件重命名事件。</summary>
    public static IDisposable SubscribeDebouncedRenamed(this IFileSystemWatcher watcher, EventHandler<FileRenamedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        watcher.DebouncedRenamed += handler;
        return new Unsubscriber(() => watcher.DebouncedRenamed -= handler);
#pragma warning restore JCC9313
    }
}
