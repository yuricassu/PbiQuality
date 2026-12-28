using System.Security.Cryptography;
using System.Text;

namespace PbiQuality.Core;

/// <summary>
/// Tells whether two texts are the same without keeping them. The key is random and stays on this computer: without it, a
/// short text such as a password cannot be found by trying one after the other.
/// </summary>
public sealed class Fingerprint
{
    public const int KeyLength = 32;
    private const int Length = 16;
    private readonly byte[] _key;

    public Fingerprint(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != KeyLength) throw new ArgumentException($"The key must have {KeyLength} bytes.", nameof(key));
        _key = [.. key];
        KeyId = Of("PbiQuality key id");
    }

    /// <summary>A key for one comparison only: nothing it makes can be compared later.</summary>
    public static Fingerprint Temporary() => new(NewKey());

    public static byte[] NewKey() => RandomNumberGenerator.GetBytes(KeyLength);

    /// <summary>Tells which key made a fingerprint, and nothing about the key. Those of different keys are never compared.</summary>
    public string KeyId { get; }

    public string Of(string text) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(text ?? throw new ArgumentNullException(nameof(text)))).AsSpan(0, Length));
}
