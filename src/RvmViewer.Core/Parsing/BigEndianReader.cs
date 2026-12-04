using System.Buffers.Binary;
using System.Text;

namespace RvmViewer.Core.Parsing;

/// <summary>RVM은 빅엔디언 32비트 워드 단위 포맷입니다. 파일 전체를 메모리에 올려 읽습니다.</summary>
internal sealed class BigEndianReader
{
    private readonly byte[] _data;
    private readonly Encoding _encoding;

    public BigEndianReader(byte[] data, Encoding encoding)
    {
        _data = data;
        _encoding = encoding;
    }

    public long Position { get; set; }
    public long Length => _data.Length;
    public bool CanRead(long bytes) => Position + bytes <= _data.Length;

    public uint ReadUInt32()
    {
        Ensure(4);
        uint v = BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan((int)Position, 4));
        Position += 4;
        return v;
    }

    public uint PeekUInt32(long offset)
    {
        long p = Position + offset;
        if (p < 0 || p + 4 > _data.Length) return uint.MaxValue;
        return BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan((int)p, 4));
    }

    public float ReadSingle()
    {
        Ensure(4);
        float v = BinaryPrimitives.ReadSingleBigEndian(_data.AsSpan((int)Position, 4));
        Position += 4;
        return v;
    }

    /// <summary>RVM 문자열: 워드 수(uint32) + (워드 수 × 4) 바이트, NUL 패딩.</summary>
    public string ReadString()
    {
        uint words = ReadUInt32();
        long bytes = (long)words * 4;
        if (bytes > 1 << 20 || !CanRead(bytes))
            throw new RvmFormatException($"비정상적인 문자열 길이 {words} words", Position - 4);

        var span = _data.AsSpan((int)Position, (int)bytes);
        Position += bytes;
        int nul = span.IndexOf((byte)0);
        if (nul >= 0) span = span[..nul];
        return _encoding.GetString(span).Trim();
    }

    private void Ensure(int bytes)
    {
        if (Position + bytes > _data.Length)
            throw new RvmFormatException("파일 끝을 넘어 읽으려 했습니다.", Position);
    }
}

public sealed class RvmFormatException : Exception
{
    public long Offset { get; }

    public RvmFormatException(string message, long offset)
        : base($"{message} (offset 0x{offset:X8})")
    {
        Offset = offset;
    }
}
