using System.Text;

namespace RvmViewer.Core.Parsing;

public static class TextEncodings
{
    private static bool _registered;

    /// <summary>CP949(EUC-KR 확장) 등 코드페이지 인코딩을 사용 가능하게 등록합니다.</summary>
    public static void EnsureRegistered()
    {
        if (_registered) return;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        _registered = true;
    }

    /// <summary>
    /// 기본 인코딩: CP949. ASCII는 그대로 읽히고, 한글 이름/속성도 깨지지 않습니다.
    /// </summary>
    public static Encoding Default
    {
        get
        {
            EnsureRegistered();
            return Encoding.GetEncoding(949);
        }
    }

    public static Encoding Get(string name)
    {
        EnsureRegistered();
        return int.TryParse(name, out int cp) ? Encoding.GetEncoding(cp) : Encoding.GetEncoding(name);
    }
}
