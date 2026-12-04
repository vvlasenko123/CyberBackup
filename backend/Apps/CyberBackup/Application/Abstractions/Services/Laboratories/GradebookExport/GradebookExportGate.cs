using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Laboratories.GradebookExport;

/// <summary>
/// Слоты одновременных выгрузок ведомости на экземпляр API (синглтон). Запрос не ждёт освободившегося слота:
/// очередь из тяжёлых выгрузок держала бы потоки и память, поэтому лишний запрос сразу получает 429
/// </summary>
public sealed class GradebookExportGate
{
    private readonly SemaphoreSlim _slots;

    public GradebookExportGate(IOptions<GradebookExportOptions> options)
    {
        _slots = new SemaphoreSlim(options.Value.MaxConcurrentExports, options.Value.MaxConcurrentExports);
    }

    /// <summary>
    /// Занять слот без ожидания
    /// </summary>
    /// <returns>Слот, который освобождается при Dispose, или <c>null</c>, если все заняты</returns>
    public IDisposable? TryEnter() => _slots.Wait(0) ? new Slot(_slots) : null;

    private sealed class Slot(SemaphoreSlim slots) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                slots.Release();
            }
        }
    }
}
