// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO.Compression;

namespace BlueBasics;

public static partial class Extensions {

    #region Methods

    public static bool IsZipped(this byte[] data) => data.Length > 4 && BitConverter.ToInt32(data, 0) == 67324752;

    public static byte[]? UnzipIt(this byte[] data) {
        try {
            using var originalFileStream = new System.IO.MemoryStream(data);
            using var zipArchive = new ZipArchive(originalFileStream);
            if (zipArchive.GetEntry("Main.bin") is { } entry) {
                //Generic.EnsureMemoryAvailable(entry.Length);
                var result = GC.AllocateUninitializedArray<byte>(checked((int)entry.Length));
                using var stream = entry.Open();
                stream.ReadExactly(result);
                return stream.ReadByte() == -1 ? result : null;
            }
        } catch { /* Decompression fehlgeschlagen */ }
        return null;
    }

    /// <summary>
    /// Komprimiert die Daten als Main.bin.
    /// </summary>
    /// <param name="data"></param>
    /// <returns></returns>
    public static byte[]? ZipIt(this byte[] data) {
        try {
            // https://stackoverflow.com/questions/17217077/create-zip-file-from-byte
            using var compressedFileStream = new System.IO.MemoryStream();
            using (var zipArchive = new ZipArchive(compressedFileStream, ZipArchiveMode.Create, true)) {
                using var zipEntryStream = zipArchive.CreateEntry("Main.bin").Open();
                zipEntryStream.Write(data);
            } // Central Directory vor ToArray() abschließen.
            return compressedFileStream.ToArray();
        } catch { /* Kompression fehlgeschlagen */ }
        return null;
    }

    #endregion
}