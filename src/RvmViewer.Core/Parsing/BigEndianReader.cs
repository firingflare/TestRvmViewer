using System;
using System.Text;

namespace RvmViewer.Core.Parsing
{
    /// <summary>
    /// RVM 바이너리는 32비트 워드 단위 포맷입니다 (보통 빅엔디언, 일부 내보내기 도구는 리틀엔디언).
    /// 파일 전체를 메모리에 올려 읽습니다.
    /// </summary>
    internal sealed class BigEndianReader
    {
        private readonly byte[] _data;
        private readonly Encoding _encoding;
        private readonly bool _littleEndian;

        public BigEndianReader(byte[] data, Encoding encoding, bool littleEndian = false)
        {
            _data = data;
            _encoding = encoding;
            _littleEndian = littleEndian;
        }

        public long Position { get; set; }
        public long Length => _data.Length;
        public bool CanRead(long bytes) => Position + bytes <= _data.Length;

        public uint ReadUInt32()
        {
            Ensure(4);
            uint v = Word(Position);
            Position += 4;
            return v;
        }

        public uint PeekUInt32(long offset)
        {
            long p = Position + offset;
            if (p < 0 || p + 4 > _data.Length) return uint.MaxValue;
            return Word(p);
        }

        public float ReadSingle()
        {
            uint bits = ReadUInt32();
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }

        /// <summary>RVM 문자열: 워드 수(uint32) + (워드 수 × 4) 바이트, NUL 패딩.</summary>
        public string ReadString()
        {
            uint words = ReadUInt32();
            long bytes = (long)words * 4;
            if (bytes > 1 << 20 || !CanRead(bytes))
                throw new RvmFormatException("비정상적인 문자열 길이 " + words + " words", Position - 4);

            int start = (int)Position;
            Position += bytes;
            int len = Array.IndexOf(_data, (byte)0, start, (int)bytes);
            len = len < 0 ? (int)bytes : len - start;
            return _encoding.GetString(_data, start, len).Trim();
        }

        private uint Word(long p)
        {
            int i = (int)p;
            if (_littleEndian)
                return ((uint)_data[i + 3] << 24) | ((uint)_data[i + 2] << 16) | ((uint)_data[i + 1] << 8) | _data[i];
            return ((uint)_data[i] << 24) | ((uint)_data[i + 1] << 16) | ((uint)_data[i + 2] << 8) | _data[i + 3];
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
            : base(message + " (offset 0x" + offset.ToString("X8") + ")")
        {
            Offset = offset;
        }
    }
}
