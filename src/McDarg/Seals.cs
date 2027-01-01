using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace McDarg;

/// <summary>
/// Sealed values: 17 characters of Crockford's Base32 in lowercase, which a client gets with an
/// entry it reads in the full form and passes back with a change. The first 8 characters are a
/// seal, a keyed hash over the entry's identifier, its state as read and the time of the read; the
/// last 9 are that time in milliseconds since 1970, which 45 bits hold for more than a thousand
/// years. The key is drawn at the server's start and lives in its memory alone, so a value cannot
/// be made up, and one from before a restart no longer fits.
/// </summary>
internal sealed class Seals
{
    const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
    const int SealLength = 8;
    const int TimeLength = 9;

    readonly byte[] key = RandomNumberGenerator.GetBytes(32);

    /// <summary>When the server started, before which no sealed value it accepts was handed out.</summary>
    public DateTime Started { get; } = Clock.Now();

    public string Seal(string id, byte[] state, DateTime read)
    {
        long milliseconds = (long)(read - DateTime.UnixEpoch).TotalMilliseconds;
        return Encode(Hash(id, state, milliseconds), SealLength) + Encode((ulong)milliseconds, TimeLength);
    }

    /// <summary>The time of the read a sealed value holds, or null for a text that is no sealed value.</summary>
    public static DateTime? TimeOf(string value)
    {
        if (value.Length != SealLength + TimeLength || value.Any(character => !Alphabet.Contains(character)))
            return null;
        ulong milliseconds = Decode(value[SealLength..]);
        return milliseconds > (ulong)(DateTime.MaxValue - DateTime.UnixEpoch).TotalMilliseconds
            ? null
            : DateTime.UnixEpoch.AddMilliseconds(milliseconds);
    }

    /// <summary>Whether the sealed value was handed out for this entry in this state.</summary>
    public bool Fits(string value, string id, byte[] state) =>
        TimeOf(value) is { } read && Seal(id, state, read) == value;

    ulong Hash(string id, byte[] state, long milliseconds)
    {
        byte[] idBytes = Encoding.UTF8.GetBytes(id);
        var message = new byte[idBytes.Length + 1 + state.Length + 8];
        idBytes.CopyTo(message, 0);
        state.CopyTo(message, idBytes.Length + 1);
        BinaryPrimitives.WriteInt64BigEndian(message.AsSpan(message.Length - 8), milliseconds);
        byte[] mac = HMACSHA256.HashData(key, message);
        // The first 40 bits, which 8 characters of 5 bits hold.
        return (ulong)mac[0] << 32 | (ulong)mac[1] << 24 | (ulong)mac[2] << 16 | (ulong)mac[3] << 8 | mac[4];
    }

    static string Encode(ulong value, int length)
    {
        var characters = new char[length];
        for (int index = length - 1; index >= 0; index--)
        {
            characters[index] = Alphabet[(int)(value & 31)];
            value >>= 5;
        }
        return new string(characters);
    }

    static ulong Decode(string text)
    {
        ulong value = 0;
        foreach (char character in text)
            value = value << 5 | (uint)Alphabet.IndexOf(character);
        return value;
    }
}
