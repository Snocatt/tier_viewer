using System.IO;
using System.Security.Cryptography;

namespace TierViewer;

/// <summary>
/// A content fingerprint that survives renames and moves: SHA-256 over the file size and
/// 64 KB from the start, middle and end. Reads ~192 KB per file and never writes to it.
/// </summary>
public static class Fingerprint
{
    const int Chunk = 64 * 1024;

    public static string? Compute(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                                          Chunk, FileOptions.RandomAccess);
            long size = fs.Length;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(BitConverter.GetBytes(size));
            var buffer = new byte[Chunk];
            foreach (var offset in Offsets(size))
            {
                fs.Position = offset;
                int read = 0, n;
                while (read < Chunk && (n = fs.Read(buffer, read, Chunk - read)) > 0) read += n;
                sha.AppendData(buffer, 0, read);
            }
            return "v1:" + Convert.ToHexString(sha.GetHashAndReset(), 0, 16).ToLowerInvariant();
        }
        catch (Exception)
        {
            return null; // unreadable right now; tried again next time
        }
    }

    static IEnumerable<long> Offsets(long size)
    {
        if (size <= 3L * Chunk) // small file: hash all of it, chunk by chunk
        {
            for (long o = 0; o < size; o += Chunk) yield return o;
            yield break;
        }
        yield return 0;
        yield return size / 2 - Chunk / 2;
        yield return size - Chunk;
    }
}
