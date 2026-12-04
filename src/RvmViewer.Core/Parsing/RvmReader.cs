using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using RvmViewer.Core.Model;

namespace RvmViewer.Core.Parsing
{
    public sealed class RvmReaderOptions
    {
        /// <summary>문자열 디코딩 인코딩. 기본 CP949.</summary>
        public Encoding Encoding { get; set; } = TextEncodings.Default;

        /// <summary>
        /// 청크를 읽은 뒤 다음 청크 헤더가 바로 나오지 않으면, 최대 이 워드 수만큼 앞으로 탐색해 다음 청크를 찾습니다.
        /// Tribon/PDMS 버전별로 필드가 추가된 경우를 견디기 위한 장치이며, 건너뛴 내용은 경고로 남깁니다.
        /// </summary>
        public int MaxResyncWords { get; set; } = 64;

        /// <summary>경고 메시지 최대 보관 개수 (같은 문제가 수만 번 반복되는 경우 대비).</summary>
        public int MaxWarnings { get; set; } = 500;

        /// <summary>텍스트 RVM 의 PRIM 행렬 표기 방식. 형상이 엉뚱하게 배치되면 바꿔 보세요.</summary>
        public TextMatrixLayout TextMatrixLayout { get; set; } = TextMatrixLayout.Auto;
    }

    /// <summary>
    /// AVEVA RVM 바이너리 파서.
    /// 구조: HEAD → MODL → (CNTB … CNTE | PRIM | OBST | INSU | COLR)* → END:
    /// 각 청크 헤더 = 문자 4개(각각 uint32 BE) + nextOffset(uint32) + 미상(uint32).
    /// </summary>
    public sealed class RvmReader
    {
        internal static readonly HashSet<string> KnownChunks = new HashSet<string>
        {
            "HEAD", "MODL", "CNTB", "CNTE", "PRIM", "OBST", "INSU", "COLR", "END:",
        };

        private readonly RvmReaderOptions _options;
        private BigEndianReader _r;
        private RvmFile _file;
        private int _warningCount;

        public RvmReader(RvmReaderOptions options = null)
        {
            _options = options ?? new RvmReaderOptions();
        }

        public static RvmFile ReadFile(string path, RvmReaderOptions options = null)
            => new RvmReader(options).Read(File.ReadAllBytes(path), path);

        public RvmFile Read(byte[] data, string path = "")
        {
            var format = DetectFormat(data);
            if (format == RvmFileFormat.Text)
                return new TextRvmReader(_options).Read(data, path);
            if (format != RvmFileFormat.BinaryBigEndian && format != RvmFileFormat.BinaryLittleEndian)
                throw new RvmFormatException(DescribeUnsupported(format, data), 0);

            _r = new BigEndianReader(data, _options.Encoding, format == RvmFileFormat.BinaryLittleEndian);
            _file = new RvmFile { FilePath = path, Format = format };
            _warningCount = 0;

            uint nextOffset;
            string id = ReadChunkHeader(out nextOffset);
            if (id != "HEAD")
                throw new RvmFormatException("첫 청크가 HEAD가 아니라 '" + Printable(id) + "' 입니다. 파일 앞부분: " + HexPreview(data, 32), 0);
            ParseHead();

            var stack = new Stack<RvmGroup>();
            RvmGroup implicitRoot = null;

            while (true)
            {
                if (!_r.CanRead(24))
                {
                    Warn("END: 청크 없이 파일이 끝났습니다.");
                    break;
                }

                long headerPos = _r.Position;
                id = ReadChunkHeader(out nextOffset);
                Count(id);

                switch (id)
                {
                    case "MODL":
                        ParseModl();
                        break;

                    case "CNTB":
                    {
                        var g = ParseCntb();
                        g.Index = _file.AllGroups.Count;
                        _file.AllGroups.Add(g);
                        if (stack.Count > 0)
                        {
                            g.Parent = stack.Peek();
                            stack.Peek().Children.Add(g);
                        }
                        else
                        {
                            _file.Roots.Add(g);
                        }
                        stack.Push(g);
                        break;
                    }

                    case "CNTE":
                        _r.ReadUInt32(); // version
                        if (stack.Count == 0) Warn("짝이 맞지 않는 CNTE (offset 0x" + headerPos.ToString("X8") + ")");
                        else stack.Pop();
                        break;

                    case "PRIM":
                    case "OBST":
                    case "INSU":
                    {
                        var prim = ParsePrimitive(id);
                        RvmGroup owner;
                        if (stack.Count > 0)
                        {
                            owner = stack.Peek();
                        }
                        else
                        {
                            if (implicitRoot == null)
                            {
                                implicitRoot = new RvmGroup { Name = "(그룹 없는 프리미티브)", Index = _file.AllGroups.Count };
                                _file.AllGroups.Add(implicitRoot);
                                _file.Roots.Add(implicitRoot);
                                Warn("CNTB 밖에 있는 프리미티브를 임시 그룹에 넣었습니다.");
                            }
                            owner = implicitRoot;
                        }
                        if (prim != null)
                        {
                            prim.Owner = owner;
                            owner.Primitives.Add(prim);
                        }
                        break;
                    }

                    case "COLR":
                        ParseColr();
                        break;

                    case "END:":
                        if (stack.Count > 0) Warn("END: 시점에 닫히지 않은 CNTB가 " + stack.Count + "개 있습니다.");
                        return _file;

                    default:
                        Warn("알 수 없는 청크 '" + Printable(id) + "' (offset 0x" + headerPos.ToString("X8") +
                             ", nextOffset=0x" + nextOffset.ToString("X8") + ") - 건너뜁니다.");
                        SkipUnknown(headerPos, nextOffset);
                        continue;
                }

                Resync(id, headerPos);
            }

            return _file;
        }

        // ---------------------------------------------------------------- format detection

        /// <summary>파일 앞부분으로 RVM 형식을 판별합니다.</summary>
        public static RvmFileFormat DetectFormat(byte[] data)
        {
            if (data.Length < 16) return RvmFileFormat.Unknown;

            // 바이너리: 'H','E','A','D' 가 각각 32비트 워드에 들어 있음
            if (IsWordChars(data, false, "HEAD")) return RvmFileFormat.BinaryBigEndian;
            if (IsWordChars(data, true, "HEAD")) return RvmFileFormat.BinaryLittleEndian;

            // 텍스트: BOM/공백 뒤에 "HEAD" 글자
            int i = 0;
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) i = 3;
            while (i < data.Length && (data[i] == ' ' || data[i] == '\t' || data[i] == '\r' || data[i] == '\n')) i++;
            if (i + 4 <= data.Length && data[i] == 'H' && data[i + 1] == 'E' && data[i + 2] == 'A' && data[i + 3] == 'D')
                return RvmFileFormat.Text;

            if (data[0] == 0x1F && data[1] == 0x8B) return RvmFileFormat.GZip;
            if (data[0] == 'P' && data[1] == 'K') return RvmFileFormat.Zip;
            return RvmFileFormat.Unknown;
        }

        private static bool IsWordChars(byte[] data, bool littleEndian, string text)
        {
            for (int k = 0; k < text.Length; k++)
            {
                int i = k * 4;
                uint w = littleEndian
                    ? ((uint)data[i + 3] << 24) | ((uint)data[i + 2] << 16) | ((uint)data[i + 1] << 8) | data[i]
                    : ((uint)data[i] << 24) | ((uint)data[i + 1] << 16) | ((uint)data[i + 2] << 8) | data[i + 3];
                if (w != text[k]) return false;
            }
            return true;
        }

        private static string DescribeUnsupported(RvmFileFormat format, byte[] data)
        {
            string head = " 파일 앞부분: " + HexPreview(data, 32);
            switch (format)
            {
                case RvmFileFormat.GZip:
                    return "gzip으로 압축된 파일입니다. 압축을 푼 뒤 여세요." + head;
                case RvmFileFormat.Zip:
                    return "zip으로 압축된 파일입니다. 압축을 푼 뒤 여세요." + head;
                default:
                    return "알 수 없는 형식입니다 (RVM HEAD 청크를 찾지 못함)." + head;
            }
        }

        /// <summary>앞부분 바이트를 16진수 + ASCII 로 표시 (진단용).</summary>
        public static string HexPreview(byte[] data, int count)
        {
            int n = System.Math.Min(count, data.Length);
            var hex = new StringBuilder();
            var asc = new StringBuilder();
            for (int i = 0; i < n; i++)
            {
                hex.Append(data[i].ToString("X2")).Append(' ');
                asc.Append(data[i] >= 32 && data[i] < 127 ? (char)data[i] : '.');
            }
            return "[" + hex.ToString().TrimEnd() + "] \"" + asc + "\"";
        }

        // ---------------------------------------------------------------- chunks

        private void ParseHead()
        {
            var h = _file.Header;
            h.Version = _r.ReadUInt32();
            h.Info = _r.ReadString();
            h.Note = _r.ReadString();
            h.Date = _r.ReadString();
            h.User = _r.ReadString();
            if (h.Version >= 2 && !LooksLikeChunkHeader(0, true))
                h.Encoding = _r.ReadString();
            Resync("HEAD", 0);
        }

        private void ParseModl()
        {
            _file.ModelVersion = _r.ReadUInt32();
            _file.ModelProject = _r.ReadString();
            _file.ModelName = _r.ReadString();
        }

        private RvmGroup ParseCntb()
        {
            var g = new RvmGroup
            {
                Version = _r.ReadUInt32(),
                Name = _r.ReadString(),
            };
            g.Translation = ReadVector3();
            g.MaterialId = _r.ReadUInt32();
            // 일부 버전(v3 이상)은 뒤에 추가 필드가 있습니다. Resync 가 처리합니다.
            return g;
        }

        private void ParseColr()
        {
            uint colorIndex = _r.ReadUInt32();
            uint color = _r.ReadUInt32();
            _file.Colors[colorIndex] = color & 0xFFFFFF;
        }

        private Vector3 ReadVector3() => new Vector3(_r.ReadSingle(), _r.ReadSingle(), _r.ReadSingle());

        private RvmPrimitive ParsePrimitive(string chunkId)
        {
            long start = _r.Position;
            uint version = _r.ReadUInt32();
            uint kind = _r.ReadUInt32();

            // 3x4 열 우선(column-major) 행렬: [c0 c1 c2 t]
            var m = new float[12];
            for (int i = 0; i < 12; i++) m[i] = _r.ReadSingle();
            var transform = new Matrix4x4(
                m[0], m[1], m[2], 0,
                m[3], m[4], m[5], 0,
                m[6], m[7], m[8], 0,
                m[9], m[10], m[11], 1);

            var bmin = ReadVector3();
            var bmax = ReadVector3();

            var prim = PrimitiveFactory.Create((RvmPrimitiveKind)kind, new BinarySource(_r));
            if (prim == null)
            {
                Warn("알 수 없는 프리미티브 종류 " + kind + " (offset 0x" + start.ToString("X8") + ") - 건너뜁니다.");
                return null;
            }

            prim.ChunkId = chunkId;
            prim.Version = version;
            prim.Transform = transform;
            prim.LocalBoundsMin = bmin;
            prim.LocalBoundsMax = bmax;
            return prim;
        }

        private sealed class BinarySource : IPrimitiveSource
        {
            private readonly BigEndianReader _r;

            public BinarySource(BigEndianReader r)
            {
                _r = r;
            }

            public float ReadFloat() => _r.ReadSingle();
            public uint ReadUInt() => _r.ReadUInt32();

            public void CheckCount(uint n, string what)
            {
                // 남은 바이트로 불가능한 개수라면 포맷이 어긋난 것
                if (n > (_r.Length - _r.Position) / 4)
                    throw new RvmFormatException("FacetGroup " + what + " 개수가 비정상입니다: " + n, _r.Position - 4);
            }
        }

        // ---------------------------------------------------------------- chunk header / resync

        private string ReadChunkHeader(out uint nextOffset)
        {
            var c = new char[4];
            for (int i = 0; i < 4; i++)
            {
                uint w = _r.ReadUInt32();
                c[i] = w > 0 && w < 128 ? (char)w : '?';
            }
            nextOffset = _r.ReadUInt32();
            _r.ReadUInt32(); // 용도 미상
            return new string(c);
        }

        private static bool IsChunkChar(uint w)
            => (w >= 'A' && w <= 'Z') || (w >= '0' && w <= '9') || w == ':';

        /// <summary>
        /// offset 위치가 청크 헤더처럼 보이는지 검사합니다.
        /// knownOnly=false 이면 알려지지 않은 청크라도 ID 가 [A-Z0-9:] 4글자면 헤더로 인정합니다.
        /// </summary>
        private bool LooksLikeChunkHeader(long offset, bool knownOnly = false)
        {
            var c = new char[4];
            for (int i = 0; i < 4; i++)
            {
                uint w = _r.PeekUInt32(offset + i * 4);
                if (!IsChunkChar(w)) return false;
                c[i] = (char)w;
            }
            return !knownOnly || KnownChunks.Contains(new string(c));
        }

        /// <summary>
        /// 청크 하나를 읽은 직후 호출. 다음 위치가 청크 헤더가 아니면 앞으로 탐색해 맞춥니다.
        /// (CNTB/PRIM 은 자식 청크가 뒤따르므로 nextOffset 대신 내용 기반으로 동기화합니다.)
        /// </summary>
        private void Resync(string afterChunk, long chunkPos)
        {
            if (!_r.CanRead(16) || LooksLikeChunkHeader(0)) return;

            for (int w = 1; w <= _options.MaxResyncWords; w++)
            {
                if (LooksLikeChunkHeader(w * 4L))
                {
                    Warn(afterChunk + " 청크(offset 0x" + chunkPos.ToString("X8") + ") 뒤에 알 수 없는 데이터 " +
                         (w * 4) + " 바이트를 건너뛰었습니다.");
                    _r.Position += w * 4L;
                    return;
                }
            }
            throw new RvmFormatException(afterChunk + " 청크 다음에서 유효한 청크 헤더를 찾지 못했습니다.", _r.Position);
        }

        private void SkipUnknown(long headerPos, uint nextOffset)
        {
            // nextOffset 이 절대 바이트 위치로 보이면 그대로 사용
            if (nextOffset > headerPos && nextOffset < _r.Length)
            {
                long saved = _r.Position;
                _r.Position = nextOffset;
                if (LooksLikeChunkHeader(0, true)) return;
                _r.Position = saved;
            }

            // 아니면 다음 알려진 청크 헤더까지 선형 탐색
            for (long p = _r.Position; p + 16 <= _r.Length; p += 4)
            {
                _r.Position = p;
                if (LooksLikeChunkHeader(0, true)) return;
            }
            _r.Position = _r.Length;
        }

        private void Count(string id)
        {
            int n;
            _file.ChunkCounts.TryGetValue(id, out n);
            _file.ChunkCounts[id] = n + 1;
        }

        private void Warn(string message)
        {
            _warningCount++;
            if (_warningCount < _options.MaxWarnings) _file.Warnings.Add(message);
            else if (_warningCount == _options.MaxWarnings) _file.Warnings.Add("경고가 너무 많아 이후 경고는 생략합니다.");
        }

        private static string Printable(string s) => new string(s.Select(ch => char.IsControl(ch) ? '?' : ch).ToArray());
    }
}
