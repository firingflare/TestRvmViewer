using System.IO;
using System.Numerics;
using System.Text;
using static RvmViewer.Core.Compat;

namespace RvmViewer.Core.Export
{
    /// <summary>
    /// 뷰어 동작 확인용 샘플 모델(배관/기기/구조)을 생성합니다. 단위 mm, Z 위.
    /// 실제 RVM 을 열기 전에 뷰어 자체가 정상인지 확인하는 용도입니다.
    /// </summary>
    public static class SampleModel
    {
        public static void Write(string rvmPath)
        {
            var w = new RvmWriter().Head().Modl("SAMPLE");
            var att = new StringBuilder("CADC_Attributes_File v1.0 , start: NEW , end: END , name_end: := , sep: &end&\n");

            void Begin(string name, uint material, params string[] keyValues)
            {
                w.Cntb(name, material);
                att.Append("NEW ").AppendLine(name);
                for (int i = 0; i + 1 < keyValues.Length; i += 2)
                    att.Append(keyValues[i]).Append(" := ").Append(keyValues[i + 1]).AppendLine("&end&");
            }

            void End()
            {
                w.Cnte();
                att.AppendLine("END");
            }

            Begin("/SAMPLE-SITE", 1, "TYPE", "SITE", "Description", "샘플 사이트");

            // ---- 구조물: 바닥판과 기둥
            Begin("/HULL-BLOCK-B10", 10, "TYPE", "STRU", "Block", "B10");
            w.Prim(2, 0, 0, -10).F32(12000, 8000, 20);
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 == 0 ? -1 : 1) * 5500, y = (i < 2 ? -1 : 1) * 3500;
                w.Prim(2, x, y, 1500).F32(300, 300, 3000);
            }
            // 브래킷 (피라미드)
            w.Prim(1, 0, 0, 3100).F32(1200, 1200, 600, 600, 0, 0, 200);
            End();

            // ---- 배관: 직관 + 엘보(원형 토러스) + 리듀서(스나웃) + 플랜지
            Begin("/PIPE-100-A", 7, "TYPE", "PIPE", "Bore", "100A", "Spec", "A1");
            Begin("/PIPE-100-A/B1", 7, "TYPE", "BRAN");
            const float r = 57, bend = 300;
            w.Prim(8, Along(Vector3.UnitX, new Vector3(-2000, -2000, 1000))).F32(r, 3000); // x: -3500..-500
            // 엘보: 로컬 +X(시작) → 월드 -Z, 로컬 +Y(끝) → 월드 +X, 굽힘 중심 (-500, -2000, 1300)
            var elbow = new Matrix4x4(
                0, 0, -1, 0,
                1, 0, 0, 0,
                0, -1, 0, 0,
                -500, -2000, 1000 + bend, 1);
            w.Prim(4, elbow).F32(bend, r, PI / 2);
            w.Prim(8, Along(Vector3.UnitZ, new Vector3(-500 + bend, -2000, 1000 + bend + 1000))).F32(r, 2000);
            w.Prim(7, Along(Vector3.UnitZ, new Vector3(-200, -2000, 3450))).F32(r, 40, 300, 0, 0, 0, 0, 0, 0); // 리듀서
            w.Prim(8, Along(Vector3.UnitZ, new Vector3(-200, -2000, 3610))).F32(110, 20); // 플랜지
            End();
            End();

            // ---- 기기: 탱크(원통 + 타원 헤드) + 구형 탱크
            Begin("/EQUI-TANK-01", 5, "TYPE", "EQUI", "Description", "청수 탱크", "Capacity", "5 m3");
            w.Prim(8, 3000, 1500, 1500).F32(800, 2000);
            w.Prim(5, 3000, 1500, 2500).F32(800, 300);
            w.Prim(5, Matrix4x4.CreateRotationX(PI) * Matrix4x4.CreateTranslation(3000, 1500, 500)).F32(800, 300);
            End();

            Begin("/EQUI-SPHERE-02", 4, "TYPE", "EQUI", "Description", "구형 압력 용기");
            w.Prim(9, -3000, 2500, 1200).F32(1600);
            w.Prim(6, -3000, 2500, 2000).F32(300, 80);
            End();

            // ---- 덕트 엘보(사각 토러스) + 면(facet) 그룹
            Begin("/HVAC-DUCT-01", 6, "TYPE", "HVAC");
            w.Prim(3, 0, 3000, 2500).F32(400, 800, 300, PI / 2);
            var pentagon = new[] { 1000f, -1000f, 2000f, -1000f, 2300f, 0f, 1500f, 600f, 700f, 0f };
            w.Prim(11, 0, 0, 0).U32(1).U32(1).U32((uint)(pentagon.Length / 2));
            for (int i = 0; i < pentagon.Length; i += 2)
                w.F32(pentagon[i], pentagon[i + 1], 3200, 0, 0, 1);
            End();

            End(); // site
            w.End();

            File.WriteAllBytes(rvmPath, w.ToArray());
            File.WriteAllText(Path.ChangeExtension(rvmPath, ".att"), att.ToString(), new UTF8Encoding(false));
        }

        /// <summary>로컬 Z 축을 dir 방향으로 돌리고 pos 로 옮기는 행렬.</summary>
        private static Matrix4x4 Along(Vector3 dir, Vector3 pos)
        {
            dir = Vector3.Normalize(dir);
            var axis = Vector3.Cross(Vector3.UnitZ, dir);
            float angle = Acos(Clamp(Vector3.Dot(Vector3.UnitZ, dir), -1f, 1f));
            var rot = axis.LengthSquared() < 1e-8f
                ? (dir.Z < 0 ? Matrix4x4.CreateRotationX(PI) : Matrix4x4.Identity)
                : Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), angle);
            return rot * Matrix4x4.CreateTranslation(pos);
        }
    }
}
