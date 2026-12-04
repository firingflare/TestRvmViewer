using System;
using System.IO;
using System.Numerics;
using System.Text;

namespace RvmViewer.Core.Export
{
    /// <summary>
    /// 최소한의 RVM 바이너리 작성기 (빅엔디언). 테스트와 샘플 파일 생성용입니다.
    /// </summary>
    public sealed class RvmWriter
    {
        private readonly MemoryStream _ms = new MemoryStream();
        private readonly bool _littleEndian;

        public RvmWriter(bool littleEndian = false)
        {
            _littleEndian = littleEndian;
        }

        public byte[] ToArray() => _ms.ToArray();

        public RvmWriter U32(uint v)
        {
            if (_littleEndian)
            {
                _ms.WriteByte((byte)v);
                _ms.WriteByte((byte)(v >> 8));
                _ms.WriteByte((byte)(v >> 16));
                _ms.WriteByte((byte)(v >> 24));
                return this;
            }
            _ms.WriteByte((byte)(v >> 24));
            _ms.WriteByte((byte)(v >> 16));
            _ms.WriteByte((byte)(v >> 8));
            _ms.WriteByte((byte)v);
            return this;
        }

        public RvmWriter F32(params float[] vs)
        {
            foreach (var v in vs) U32(BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));
            return this;
        }

        public RvmWriter Str(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            int words = (bytes.Length + 4) / 4; // NUL 종료 포함
            U32((uint)words);
            var padded = new byte[words * 4];
            bytes.CopyTo(padded, 0);
            _ms.Write(padded, 0, padded.Length);
            return this;
        }

        public RvmWriter Chunk(string id)
        {
            foreach (char c in id) U32(c);
            U32(0); // nextOffset (미사용)
            U32(0);
            return this;
        }

        public RvmWriter Head(uint version = 2)
        {
            Chunk("HEAD").U32(version).Str("AVEVA PDMS Design Mk11.6").Str("note").Str("Mon Jan 01 2026").Str("user");
            if (version >= 2) Str("Unicode UTF-8");
            return this;
        }

        public RvmWriter Modl(string name = "TESTMODEL") => Chunk("MODL").U32(1).Str("PRJ").Str(name);

        public RvmWriter Cntb(string name, uint material = 2, uint version = 2)
            => Chunk("CNTB").U32(version).Str(name).F32(0, 0, 0).U32(material);

        public RvmWriter Cnte() => Chunk("CNTE").U32(1);

        public RvmWriter End() => Chunk("END:").U32(1);

        /// <summary>항등 회전 + 평행이동 t 인 PRIM 공통부.</summary>
        public RvmWriter Prim(uint kind, float tx = 0, float ty = 0, float tz = 0, string chunk = "PRIM")
            => Prim(kind, Matrix4x4.CreateTranslation(tx, ty, tz), chunk);

        /// <summary>임의 변환의 PRIM 공통부. 행렬은 System.Numerics 규약(p' = p * M).</summary>
        public RvmWriter Prim(uint kind, Matrix4x4 m, string chunk = "PRIM")
            => Chunk(chunk).U32(1).U32(kind)
                .F32(m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.M41, m.M42, m.M43)
                .F32(-1, -1, -1, 1, 1, 1);
    }
}
