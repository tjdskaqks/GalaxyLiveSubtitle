using Android.Content;
using GalaxyLiveSubtitle.Core.Abstractions;

namespace GalaxyLiveSubtitle.Android.Platform;

/// <summary>
/// Android Storage Access Framework (SAF) stream source for streaming .onnx, .gguf, and tokens.txt files
/// from local storage or Samsung Knox Secure Folder via ContentResolver.
/// </summary>
public sealed class AndroidSafStreamSource : ISafStreamSource
{
    private readonly Context _applicationContext;

    public AndroidSafStreamSource(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _applicationContext = context.ApplicationContext ?? context;
    }

    public Task<Stream> OpenReadAsync(string contentUri, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentUri);
        ct.ThrowIfCancellationRequested();

        var parsedUri = global::Android.Net.Uri.Parse(contentUri)
            ?? throw new ArgumentException($"Invalid Android SAF content URI: '{contentUri}'.", nameof(contentUri));

        var resolver = _applicationContext.ContentResolver
            ?? throw new InvalidOperationException("Android ContentResolver is unavailable.");

        var inputStream = resolver.OpenInputStream(parsedUri)
            ?? throw new FileNotFoundException($"Unable to open SAF content stream for URI '{contentUri}'.");

        return Task.FromResult(inputStream);
    }
}
