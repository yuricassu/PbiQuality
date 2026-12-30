using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace PbiQuality.Core.Proposals;

/// <summary>What pbiq-mcp.exe asks a window for.</summary>
/// <remarks>
/// The fields of a request and of an answer keep their names for good, and no other is required, whatever the version: it is how two versions that do not
/// match can still say so.
/// </remarks>
/// <param name="Version">Of who asks. A window of another version answers with an error that says what to update.</param>
/// <param name="Tool">One of <see cref="AssistTools.All"/>.</param>
/// <param name="Arguments">As Claude sent them: not trusted. An empty object when there are none; the window refuses what is not an object.</param>
public sealed record AssistRequest(int Version, string Tool, JsonElement Arguments);

/// <param name="Version">Of the window.</param>
/// <param name="Text">JSON for Claude, or, in an error, a message for people (pt-BR).</param>
public sealed record AssistResponse(int Version, string Text, bool IsError = false);

/// <summary>
/// How pbiq-mcp.exe and the window talk: one request and one answer for each connection, each one with its length before (4 bytes, little endian)
/// and then JSON in UTF-8. The pipe itself is opened by PbiQuality.Mcp and PbiQuality.Assist, and by nobody else.
/// </summary>
public static class AssistPipe
{
    public const int Version = 1;

    /// <summary>For each message. An answer has at most <see cref="AssistTools.MaxAnswerLength"/> characters, so this is only against a broken peer.</summary>
    public const int MaxBytes = 1024 * 1024;

    // Without the version: a window of another one has to be found, to say what to update.
    private const string Prefix = "pbiquality-claude-";

    /// <summary>One for each window: the process tells them apart.</summary>
    public static string NameFor(int processId) => Prefix + processId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The window of a pipe; null for the pipe of another program.</summary>
    public static int? ProcessOf(string pipeName)
    {
        ArgumentNullException.ThrowIfNull(pipeName);
        return pipeName.StartsWith(Prefix, StringComparison.Ordinal)
            && int.TryParse(pipeName.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 && NameFor(id) == pipeName ? id : null;
    }

    /// <exception cref="InvalidDataException">Too big or too deep, or without what it needs: nothing was sent.</exception>
    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] json;
        try { json = JsonSerializer.SerializeToUtf8Bytes(message, Strict); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { throw new InvalidDataException("The message cannot be sent.", ex); }
        if (json.Length > MaxBytes) throw new InvalidDataException($"The message has {json.Length} bytes; the limit is {MaxBytes}.");
        var bytes = new byte[sizeof(int) + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, json.Length);
        json.CopyTo(bytes, sizeof(int));
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <exception cref="InvalidDataException">Not a message of this protocol, or too big: nothing of it was used.</exception>
    /// <exception cref="EndOfStreamException">The other side closed before the end.</exception>
    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken cancellationToken) where T : class
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxBytes) throw new InvalidDataException($"The message says it has {length} bytes.");
        var json = new byte[length];
        await stream.ReadExactlyAsync(json, cancellationToken).ConfigureAwait(false);
        try { return JsonSerializer.Deserialize<T>(json, Strict) ?? throw new InvalidDataException("The message is empty."); }
        catch (JsonException ex) { throw new InvalidDataException("The message is not of this protocol.", ex); }
    }

    /// <summary>A field that is missing is an error, not a null where the type says there is none.</summary>
    private static readonly JsonSerializerOptions Strict = new() { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, MaxDepth = 32 };
}
