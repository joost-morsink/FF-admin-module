namespace FfAdmin.Calculator.Function;

public class ModelCacheOptions
{
    public bool GetEnabled { get; set; } = true;
    public bool PutEnabled { get; set; } = true;

    /// <summary>
    /// When the models a request calculated are written to the cache. Await: before the response is returned, so the
    /// work is finished while the request is still running (a function host may freeze the process afterwards).
    /// Background: after the response, without waiting.
    /// </summary>
    public SnapshotWriteMode SnapshotWrite { get; set; } = SnapshotWriteMode.Await;
}

public enum SnapshotWriteMode
{
    Await,
    Background
}
