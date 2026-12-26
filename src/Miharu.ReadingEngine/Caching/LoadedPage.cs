namespace Miharu.ReadingEngine.Caching;

/// <summary>
/// Pairs a loaded disposable page resource with its estimated memory footprint in bytes.
/// </summary>
public readonly record struct LoadedPage<TPage>(TPage Page, long EstimatedSizeBytes = 0)
    where TPage : IDisposable;
