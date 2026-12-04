using System.Collections.Generic;
using RvmViewer.Core.Model;

namespace RvmViewer.Core.Geometry
{
    /// <summary>
    /// CNTB 재질(material) 번호 → RGB 색상.
    /// PDMS/E3D 기본 색상표를 근사한 값이며, 사내 표준 색상표가 있으면 <see cref="Overrides"/> 로 덮어쓰세요.
    /// RVM 파일에 COLR 청크가 있으면 그것이 최우선입니다.
    /// </summary>
    public sealed class ColorTable
    {
        private static readonly Dictionary<uint, uint> PdmsDefaults = new Dictionary<uint, uint>
        {
            [1] = 0x808080,  // grey
            [2] = 0xCC0000,  // red
            [3] = 0xED9900,  // orange
            [4] = 0xCCCC00,  // yellow
            [5] = 0x00CC00,  // green
            [6] = 0x00EEEE,  // cyan
            [7] = 0x0000CC,  // blue
            [8] = 0xDD00DD,  // violet
            [9] = 0xCC7F3F,  // brown
            [10] = 0xFFFFFF, // white
            [11] = 0xFA8072, // salmon
            [12] = 0x9E7FB3, // mauve
            [13] = 0x40E0D0, // turquoise
            [14] = 0x4B0082, // indigo
            [15] = 0x202020, // black
            [16] = 0xFF00FF, // magenta
        };

        public Dictionary<uint, uint> Overrides { get; } = new Dictionary<uint, uint>();

        public uint Resolve(uint materialId, RvmFile file = null)
        {
            uint c;
            if (file != null && file.Colors.TryGetValue(materialId, out c)) return c;
            if (Overrides.TryGetValue(materialId, out c)) return c;
            if (PdmsDefaults.TryGetValue(materialId, out c)) return c;

            // 표에 없는 번호: 번호별로 고정된 파스텔 톤
            uint h = unchecked(materialId * 2654435761u);
            uint r = 96 + (h & 0x7F), g = 96 + ((h >> 8) & 0x7F), b = 96 + ((h >> 16) & 0x7F);
            return (r << 16) | (g << 8) | b;
        }
    }
}
