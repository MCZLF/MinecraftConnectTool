using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace MinecraftConnectTool.Services;

internal static class MinecraftJarArchive
{
    private const int MaxDirectoryBytes = 16 * 1024 * 1024;
    private const int MaxEntries = 65_536;
    private const int EndSize = 22;
    private const int EntrySize = 46;

    public static ZipArchive Open(Stream stream)
    {
        // ZipArchive indexes every entry at the first GetEntry, before any metadata size check.
        ValidateDirectory(stream);
        stream.Position = 0;
        return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
    }

    public static byte[]? ReadEntry(ZipArchive archive, string name, int maxBytes)
    {
        if (archive.GetEntry(name) is not { Length: > 0 } entry || entry.Length > maxBytes)
            return null;

        using var stream = entry.Open();
        var bytes = new byte[(int)entry.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("JAR metadata is larger than its declared size.");
        return bytes;
    }

    private static void ValidateDirectory(Stream stream)
    {
        var tail = new byte[(int)Math.Min(stream.Length, EndSize + ushort.MaxValue)];
        stream.Position = stream.Length - tail.Length;
        stream.ReadExactly(tail);

        var end = tail.Length - EndSize;
        while (end >= 0 && U32(tail.AsSpan(end)) != 0x06054b50)
            end--;
        if (end < 0)
            throw InvalidDirectory();

        var footer = tail.AsSpan(end, EndSize);
        if (U16(footer[4..]) != 0 || U16(footer[6..]) != 0 || U16(footer[8..]) != U16(footer[10..])
            || U16(footer[20..]) != tail.Length - end - EndSize)
            throw InvalidDirectory();

        var directoryLimit = stream.Length - tail.Length + end;
        ulong count = U16(footer[10..]);
        ulong size = U32(footer[12..]);
        ulong offset = U32(footer[16..]);
        if (count == ushort.MaxValue || offset == uint.MaxValue || size == uint.MaxValue)
        {
            Span<byte> locator = stackalloc byte[20];
            if (directoryLimit < locator.Length)
                throw InvalidDirectory();
            stream.Position = directoryLimit - locator.Length;
            stream.ReadExactly(locator);
            var zip64Offset = U64(locator[8..]);
            if (U32(locator) != 0x07064b50 || U32(locator[4..]) != 0 || U32(locator[16..]) != 1
                || directoryLimit < 76 || zip64Offset > (ulong)(directoryLimit - 76))
                throw InvalidDirectory();

            Span<byte> zip64 = stackalloc byte[56];
            stream.Position = (long)zip64Offset;
            stream.ReadExactly(zip64);
            if (U32(zip64) != 0x06064b50 || U64(zip64[4..]) < 44
                || U32(zip64[16..]) != 0 || U32(zip64[20..]) != 0 || U64(zip64[24..]) != U64(zip64[32..]))
                throw InvalidDirectory();

            // .NET 8 switches to ZIP64 offsets only when a count or offset field is saturated.
            if (count != ushort.MaxValue && offset != uint.MaxValue)
                throw InvalidDirectory();
            directoryLimit = (long)zip64Offset;
            count = U64(zip64[32..]);
            size = U64(zip64[40..]);
            offset = U64(zip64[48..]);
        }

        if (count > MaxEntries || size > MaxDirectoryBytes || offset > (ulong)directoryLimit
            || size > (ulong)directoryLimit - offset)
            throw InvalidDirectory();

        stream.Position = (long)offset;
        var directoryEnd = stream.Position + (long)size;
        Span<byte> entry = stackalloc byte[EntrySize];
        for (ulong i = 0; i < count; i++)
        {
            if (directoryEnd - stream.Position < EntrySize)
                throw InvalidDirectory();
            stream.ReadExactly(entry);
            if (U32(entry) != 0x02014b50)
                throw InvalidDirectory();
            stream.Position += U16(entry[28..]) + U16(entry[30..]) + U16(entry[32..]);
        }

        if (stream.Position != directoryEnd)
            throw InvalidDirectory();

        // ZipArchive reads until the first non-entry signature, not just the declared count.
        if (stream.Read(entry[..4]) == 4 && U32(entry) == 0x02014b50)
            throw InvalidDirectory();
    }

    private static InvalidDataException InvalidDirectory() => new("Invalid or oversized JAR central directory.");
    private static ushort U16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
    private static uint U32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    private static ulong U64(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt64LittleEndian(bytes);
}
