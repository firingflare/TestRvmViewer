using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using RvmViewer.Core.Model;

namespace RvmViewer.Core.Parsing
{
    /// <summary>텍스트 RVM 의 PRIM 행렬 표기 방식.</summary>
    public enum TextMatrixLayout
    {
        /// <summary>줄 구조로 자동 판단: 4개씩 3줄 → 행 우선 [R|t], 그 외 → 바이너리와 같은 열 우선.</summary>
        Auto,
        /// <summary>3줄 × [r0 r1 r2 t] (행 우선).</summary>
        RowMajor,
        /// <summary>바이너리와 동일: [c0 c1 c2 t] 각 3개 (열 우선).</summary>
        ColumnMajor,
    }

    /// <summary>
    /// 텍스트(ASCII) RVM 파서. TRIBON 등에서 내보내는 형식:
    /// <code>
    /// HEAD
    ///      1     1
    /// TRIBON DESIGN
    /// (note)
    /// Date
    /// UserId
    /// MODL
    ///      1     1
    /// HULL
    /// /Model
    /// CNTB
    ///      1     1
    /// /ROOT
    ///   x y z          (원점)
    ///   material
    /// PRIM
    ///      1     1
    ///   kind
    ///   행렬 12개, bbox 6개, 매개변수…
    /// CNTE
    ///      1     1
    /// END:
    /// </code>
    /// 각 청크는 "청크 이름 줄 + 숫자 2개 줄 + 내용"이며, 내용은 다음 청크 이름 줄 앞까지입니다.
    /// 내용 줄 수가 예상과 달라도 다음 청크 이름에서 다시 맞춰지므로 버전 차이에 강합니다.
    /// </summary>
    internal sealed class TextRvmReader
    {
        private readonly RvmReaderOptions _options;
        private readonly Dictionary<string, int> _warningCounts = new Dictionary<string, int>();
        private RvmFile _file;
        private string[] _lines;
        private int _matrixRowMajor, _matrixColumnMajor;

        public TextRvmReader(RvmReaderOptions options)
        {
            _options = options;
        }

        public RvmFile Read(byte[] data, string path)
        {
            using (var reader = new StreamReader(new MemoryStream(data), _options.Encoding, true))
                _lines = reader.ReadToEnd().Split('\n');

            _file = new RvmFile { FilePath = path, Format = RvmFileFormat.Text };
            var stack = new Stack<RvmGroup>();
            RvmGroup implicitRoot = null;
            bool ended = false;

            int i = 0;
            while (i < _lines.Length && !ended)
            {
                string key = _lines[i].Trim();
                if (key.Length == 0) { i++; continue; }
                if (!IsChunkKeyword(key))
                {
                    Warn("청크 이름이 아닌 줄을 건너뜀 (" + (i + 1) + "행: " + Truncate(key) + ")");
                    i++;
                    continue;
                }

                int chunkLine = i + 1;
                i++;
                // 청크 이름 다음 줄: 숫자 2개 (버전 등)
                int[] header = i < _lines.Length ? ParseInts(_lines[i]) : null;
                if (header != null) i++;
                uint version = header != null && header.Length > 0 ? (uint)header[0] : 0;

                // 내용: 다음 청크 이름 줄 전까지
                int bodyStart = i;
                while (i < _lines.Length && !IsChunkKeyword(_lines[i].Trim())) i++;
                var body = new List<string>();
                for (int k = bodyStart; k < i; k++) body.Add(_lines[k].TrimEnd('\r'));

                Count(key);
                switch (key)
                {
                    case "HEAD":
                        ParseHead(version, body);
                        break;

                    case "MODL":
                        _file.ModelVersion = version;
                        _file.ModelProject = StringAt(body, 0);
                        _file.ModelName = StringAt(body, 1);
                        break;

                    case "CNTB":
                    {
                        var g = ParseCntb(version, body, chunkLine);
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
                        if (stack.Count == 0) Warn("짝이 맞지 않는 CNTE");
                        else stack.Pop();
                        break;

                    case "PRIM":
                    case "OBST":
                    case "INSU":
                    {
                        var prim = ParsePrimitive(key, header, body, chunkLine);
                        if (prim == null) break;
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
                            }
                            owner = implicitRoot;
                        }
                        prim.Owner = owner;
                        owner.Primitives.Add(prim);
                        break;
                    }

                    case "COLR":
                    {
                        var nums = Numbers(body);
                        if (nums.Count >= 2) _file.Colors[(uint)nums[0].Value] = (uint)nums[1].Value & 0xFFFFFF;
                        break;
                    }

                    case "END:":
                        ended = true;
                        break;
                }
            }

            if (!ended) Warn("END: 청크 없이 파일이 끝났습니다.");
            if (stack.Count > 0) Warn("닫히지 않은 CNTB가 " + stack.Count + "개 있습니다.");

            _file.Warnings.Insert(0, string.Format("텍스트 RVM: {0:N0}줄, PRIM 행렬 표기 판단 - 행 우선 {1:N0}, 열 우선 {2:N0} (설정: {3})",
                _lines.Length, _matrixRowMajor, _matrixColumnMajor, _options.TextMatrixLayout));
            foreach (var kv in _warningCounts)
                _file.Warnings.Add(kv.Value > 1 ? kv.Key + " ×" + kv.Value.ToString("N0") : kv.Key);
            return _file;
        }

        // ------------------------------------------------------------------ chunks

        private void ParseHead(uint version, List<string> body)
        {
            var h = _file.Header;
            h.Version = version;
            h.Info = StringAt(body, 0);
            h.Note = StringAt(body, 1);
            h.Date = StringAt(body, 2);
            h.User = StringAt(body, 3);
            h.Encoding = StringAt(body, 4);
        }

        private RvmGroup ParseCntb(uint version, List<string> body, int chunkLine)
        {
            var g = new RvmGroup { Version = version, Name = StringAt(body, 0) };
            var nums = Numbers(body, 1);
            if (nums.Count >= 3) g.Translation = new Vector3(nums[0].Value, nums[1].Value, nums[2].Value);
            if (nums.Count >= 4) g.MaterialId = (uint)Math.Max(0, nums[3].Value);
            if (nums.Count < 4) Warn("CNTB 내용이 예상보다 짧음 (원점/재질 누락)");
            return g;
        }

        private RvmPrimitive ParsePrimitive(string chunkId, int[] header, List<string> body, int chunkLine)
        {
            var nums = Numbers(body);
            if (nums.Count == 0)
            {
                Warn(chunkId + " 내용이 비어 있음");
                return null;
            }

            // 종류(kind)는 보통 내용 첫 숫자. 없으면 헤더 두 번째 숫자를 시도.
            int pos = 0;
            int kind = (int)nums[0].Value;
            if (kind < 1 || kind > 11)
            {
                if (header != null && header.Length > 1 && header[1] >= 1 && header[1] <= 11)
                {
                    kind = header[1];
                }
                else
                {
                    Warn("알 수 없는 프리미티브 종류 " + kind + " (" + chunkLine + "행 부근)");
                    return null;
                }
            }
            else
            {
                pos = 1;
            }

            if (nums.Count - pos < 18)
            {
                Warn("PRIM 행렬/범위 값이 부족함 (" + chunkLine + "행 부근)");
                return null;
            }

            var transform = ReadMatrix(nums, pos);
            pos += 12;
            var bmin = new Vector3(nums[pos].Value, nums[pos + 1].Value, nums[pos + 2].Value);
            var bmax = new Vector3(nums[pos + 3].Value, nums[pos + 4].Value, nums[pos + 5].Value);
            pos += 6;

            var rkind = (RvmPrimitiveKind)kind;
            int expected = PrimitiveFactory.ParameterCount(rkind);
            int available = nums.Count - pos;
            if (expected >= 0 && available != expected)
                Warn(string.Format("{0} 매개변수 개수 {1}개 (예상 {2}개) - 부족분은 0으로 처리", rkind, available, expected));

            RvmPrimitive prim;
            try
            {
                prim = PrimitiveFactory.Create(rkind, new TokenSource(nums, pos));
            }
            catch (RvmFormatException ex)
            {
                Warn(rkind + " 읽기 실패 - 건너뜀: " + ex.Message);
                return null;
            }
            if (prim == null) return null;

            prim.ChunkId = chunkId;
            prim.Version = header != null && header.Length > 0 ? (uint)header[0] : 0;
            prim.Transform = transform;
            prim.LocalBoundsMin = bmin;
            prim.LocalBoundsMax = bmax;
            return prim;
        }

        /// <summary>
        /// 행렬 12개 값을 읽습니다. 첫 값이 있는 줄에 숫자가 정확히 4개면 행 우선 [r0 r1 r2 t] × 3줄로 봅니다.
        /// </summary>
        private Matrix4x4 ReadMatrix(List<Num> nums, int pos)
        {
            bool rowMajor;
            switch (_options.TextMatrixLayout)
            {
                case TextMatrixLayout.RowMajor: rowMajor = true; break;
                case TextMatrixLayout.ColumnMajor: rowMajor = false; break;
                default:
                    int line = nums[pos].Line;
                    int onLine = nums.Count(n => n.Line == line);
                    bool startsLine = pos == 0 || nums[pos - 1].Line != line;
                    rowMajor = startsLine && onLine == 4;
                    break;
            }

            var m = new float[12];
            for (int k = 0; k < 12; k++) m[k] = nums[pos + k].Value;

            if (rowMajor)
            {
                _matrixRowMajor++;
                // 행: [r00 r01 r02 t0] [r10 r11 r12 t1] [r20 r21 r22 t2]  → 월드 = R·p + t
                // System.Numerics 행벡터 규약으로는 R 의 전치가 들어갑니다.
                return new Matrix4x4(
                    m[0], m[4], m[8], 0,
                    m[1], m[5], m[9], 0,
                    m[2], m[6], m[10], 0,
                    m[3], m[7], m[11], 1);
            }

            _matrixColumnMajor++;
            return new Matrix4x4(
                m[0], m[1], m[2], 0,
                m[3], m[4], m[5], 0,
                m[6], m[7], m[8], 0,
                m[9], m[10], m[11], 1);
        }

        // ------------------------------------------------------------------ helpers

        private struct Num
        {
            public float Value;
            public int Line; // 내용 안에서의 줄 번호
        }

        private sealed class TokenSource : IPrimitiveSource
        {
            private readonly List<Num> _nums;
            private int _pos;

            public TokenSource(List<Num> nums, int pos)
            {
                _nums = nums;
                _pos = pos;
            }

            public float ReadFloat() => _pos < _nums.Count ? _nums[_pos++].Value : 0f;

            public uint ReadUInt()
            {
                float v = ReadFloat();
                return v > 0 ? (uint)v : 0u;
            }

            public void CheckCount(uint n, string what)
            {
                if (n > _nums.Count - _pos)
                    throw new RvmFormatException("FacetGroup " + what + " 개수가 비정상입니다: " + n, 0);
            }
        }

        private static List<Num> Numbers(List<string> body, int startLine = 0)
        {
            var result = new List<Num>();
            for (int l = startLine; l < body.Count; l++)
            {
                foreach (var tok in body[l].Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                {
                    float v;
                    if (float.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                        result.Add(new Num { Value = v, Line = l });
                }
            }
            return result;
        }

        private static int[] ParseInts(string line)
        {
            var toks = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (toks.Length == 0) return null;
            var result = new int[toks.Length];
            for (int k = 0; k < toks.Length; k++)
                if (!int.TryParse(toks[k], NumberStyles.Integer, CultureInfo.InvariantCulture, out result[k])) return null;
            return result;
        }

        private static string StringAt(List<string> body, int index) => index < body.Count ? body[index].Trim() : "";

        private static bool IsChunkKeyword(string s) => s.Length == 4 && RvmReader.KnownChunks.Contains(s);

        private void Count(string id)
        {
            int n;
            _file.ChunkCounts.TryGetValue(id, out n);
            _file.ChunkCounts[id] = n + 1;
        }

        /// <summary>같은 경고는 묶어서 횟수로 표시합니다.</summary>
        private void Warn(string message)
        {
            int n;
            _warningCounts.TryGetValue(message, out n);
            if (n == 0 && _warningCounts.Count >= _options.MaxWarnings) return;
            _warningCounts[message] = n + 1;
        }

        private static string Truncate(string s) => s.Length > 60 ? s.Substring(0, 60) + "…" : s;
    }
}
