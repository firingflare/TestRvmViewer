using System;
using System.Text;

namespace RvmViewer.Core.Parsing
{
    public static class TextEncodings
    {
        static TextEncodings()
        {
            // .NET Framework 는 코드페이지를 기본 지원합니다.
            // (.NET Core/5+ 에서 실행될 때만 CodePagesEncodingProvider 등록이 필요)
            try
            {
                var t = Type.GetType("System.Text.CodePagesEncodingProvider, System.Text.Encoding.CodePages", false);
                if (t?.GetProperty("Instance")?.GetValue(null) is EncodingProvider provider)
                    Encoding.RegisterProvider(provider);
            }
            catch
            {
                // 무시
            }
        }

        /// <summary>
        /// 기본 인코딩: CP949. ASCII는 그대로 읽히고, 한글 이름/속성도 깨지지 않습니다.
        /// </summary>
        public static Encoding Default => Encoding.GetEncoding(949);

        public static Encoding Get(string name)
        {
            int cp;
            return int.TryParse(name, out cp) ? Encoding.GetEncoding(cp) : Encoding.GetEncoding(name);
        }
    }
}
