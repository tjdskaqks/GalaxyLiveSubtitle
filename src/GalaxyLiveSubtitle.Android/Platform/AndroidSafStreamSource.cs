using Android.Content;
using Android.Provider;
using GalaxyLiveSubtitle.Core.Abstractions;

namespace GalaxyLiveSubtitle.Android.Platform;

/// <summary>
/// Android Storage Access Framework (SAF) stream source and tree helper for streaming .onnx, .gguf, and tokens.txt
/// files to/from local storage or Samsung Knox Secure Folder via ContentResolver &amp; DocumentsContract.
/// </summary>
public sealed class AndroidSafStreamSource : ISafStreamSource
{
    private const int CopyBufferSizeBytes = 80 * 1024;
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

    /// <summary>
    /// Lists direct child files in a SAF tree URI selected via ACTION_OPEN_DOCUMENT_TREE.
    /// Returns a case-insensitive map of DisplayName -> Document URI.
    /// </summary>
    public static Dictionary<string, global::Android.Net.Uri> ListTreeChildren(
        Context context,
        global::Android.Net.Uri treeUri)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(treeUri);

        var result = new Dictionary<string, global::Android.Net.Uri>(StringComparer.OrdinalIgnoreCase);
        var resolver = context.ContentResolver
            ?? throw new InvalidOperationException("Android ContentResolver is unavailable.");

        var treeDocId = DocumentsContract.GetTreeDocumentId(treeUri);
        var childrenUri = DocumentsContract.BuildChildDocumentsUriUsingTree(treeUri, treeDocId);
        if (childrenUri is null)
        {
            return result;
        }

        string[] projection =
        [
            DocumentsContract.Document.ColumnDocumentId,
            DocumentsContract.Document.ColumnDisplayName,
            DocumentsContract.Document.ColumnMimeType
        ];

        using var cursor = resolver.Query(childrenUri, projection, null, null, null);
        if (cursor is null)
        {
            return result;
        }

        while (cursor.MoveToNext())
        {
            var docId = cursor.GetString(0);
            var displayName = cursor.GetString(1);
            var mimeType = cursor.GetString(2);

            if (string.IsNullOrWhiteSpace(docId)
                || string.IsNullOrWhiteSpace(displayName)
                || string.Equals(mimeType, DocumentsContract.Document.MimeTypeDir, StringComparison.Ordinal))
            {
                continue;
            }

            var docUri = DocumentsContract.BuildDocumentUriUsingTree(treeUri, docId);
            if (docUri is not null)
            {
                result[displayName.Trim()] = docUri;
            }
        }

        return result;
    }

    /// <summary>
    /// Streams a local private model file into a user-selected SAF folder (overwriting if a same-named file exists)
    /// so it can be moved into Samsung Knox Secure Folder without re-downloading.
    /// </summary>
    public static async Task ExportFileToTreeAsync(
        Context context,
        global::Android.Net.Uri treeUri,
        IReadOnlyDictionary<string, global::Android.Net.Uri> existingChildren,
        string fileName,
        string sourcePath,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(treeUri);
        ArgumentNullException.ThrowIfNull(existingChildren);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        var resolver = context.ContentResolver
            ?? throw new InvalidOperationException("Android ContentResolver is unavailable.");

        global::Android.Net.Uri targetDocUri;
        if (existingChildren.TryGetValue(fileName, out var existingUri))
        {
            targetDocUri = existingUri;
        }
        else
        {
            var treeDocId = DocumentsContract.GetTreeDocumentId(treeUri);
            var parentDocUri = DocumentsContract.BuildDocumentUriUsingTree(treeUri, treeDocId)
                ?? throw new IOException("선택한 폴더의 문서 URI를 생성할 수 없습니다.");
            targetDocUri = DocumentsContract.CreateDocument(resolver, parentDocUri, "application/octet-stream", fileName)
                ?? throw new IOException($"대상 폴더에 '{fileName}' 파일을 생성할 수 없습니다.");
        }

        await using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSizeBytes, useAsync: true);
        using var output = resolver.OpenOutputStream(targetDocUri, "wt")
            ?? throw new IOException($"대상 파일 '{fileName}' 쓰기 스트림을 열 수 없습니다.");

        await input.CopyToAsync(output, CopyBufferSizeBytes, ct).ConfigureAwait(false);
        await output.FlushAsync(ct).ConfigureAwait(false);
    }
}
