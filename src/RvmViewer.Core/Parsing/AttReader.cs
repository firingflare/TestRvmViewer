using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RvmViewer.Core.Model;

namespace RvmViewer.Core.Parsing
{
    /// <summary>ATT 파일의 한 요소 (NEW ~ END).</summary>
    public sealed class AttNode
    {
        public string Name { get; set; } = "";
        public AttNode Parent { get; set; }
        public List<AttNode> Children { get; } = new List<AttNode>();
        public List<KeyValuePair<string, string>> Attributes { get; } = new List<KeyValuePair<string, string>>();
    }

    public sealed class AttFile
    {
        public List<AttNode> Roots { get; } = new List<AttNode>();
        public List<string> Warnings { get; } = new List<string>();
        public int NodeCount { get; set; }
    }

    public sealed class AttMatchResult
    {
        public int Matched { get; set; }
        public int MatchedByNameOnly { get; set; }
        public int Unmatched { get; set; }
        public List<string> UnmatchedSamples { get; } = new List<string>();
    }

    /// <summary>
    /// ATT(속성) 텍스트 파일 파서. 일반적인 형태:
    /// <code>
    /// CADC_Attributes_File v1.0 , start: NEW , end: END , name_end: := , sep: &amp;end&amp;
    /// NEW /SITE-A
    /// TYPE := SITE&amp;end&amp;
    /// NEW /ZONE-1
    /// ...
    /// END
    /// END
    /// </code>
    /// 헤더에 구분자가 명시되어 있으면 그것을 따르고, 없으면 기본값을 씁니다.
    /// </summary>
    public static class AttReader
    {
        /// <summary>경로 구분용 문자 (이름에 나오지 않는 제어 문자).</summary>
        public const char PathSeparator = '\u001F';

        public static AttFile ReadFile(string path, Encoding encoding = null)
        {
            using (var reader = new StreamReader(path, encoding ?? TextEncodings.Default, true))
                return Read(reader);
        }

        public static AttFile Read(TextReader reader)
        {
            string start = "NEW", end = "END", nameEnd = ":=", sep = "&end&";
            var result = new AttFile();
            var stack = new Stack<AttNode>();

            string line;
            int lineNo = 0;
            while ((line = reader.ReadLine()) != null)
            {
                lineNo++;
                string t = line.Trim();
                if (t.Length == 0) continue;

                if (lineNo == 1 && t.StartsWith("CADC_Attributes_File", StringComparison.OrdinalIgnoreCase))
                {
                    start = HeaderValue(t, "start:") ?? start;
                    end = HeaderValue(t, "end:") ?? end;
                    nameEnd = HeaderValue(t, "name_end:") ?? nameEnd;
                    sep = HeaderValue(t, "sep:") ?? sep;
                    continue;
                }

                if (t.StartsWith(start + " ", StringComparison.Ordinal) || t == start)
                {
                    var node = new AttNode { Name = t.Length > start.Length ? t.Substring(start.Length).Trim() : "" };
                    result.NodeCount++;
                    if (stack.Count > 0)
                    {
                        node.Parent = stack.Peek();
                        stack.Peek().Children.Add(node);
                    }
                    else
                    {
                        result.Roots.Add(node);
                    }
                    stack.Push(node);
                    continue;
                }

                if (t == end)
                {
                    if (stack.Count > 0) stack.Pop();
                    else if (result.Warnings.Count < 100) result.Warnings.Add(lineNo + "행: 짝이 맞지 않는 " + end);
                    continue;
                }

                if (stack.Count == 0)
                {
                    if (result.Warnings.Count < 100) result.Warnings.Add(lineNo + "행: 요소 밖의 내용을 무시합니다: " + Truncate(t));
                    continue;
                }

                foreach (var part in t.Split(new[] { sep }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int idx = part.IndexOf(nameEnd, StringComparison.Ordinal);
                    if (idx <= 0) continue;
                    string key = part.Substring(0, idx).Trim();
                    string value = part.Substring(idx + nameEnd.Length).Trim();
                    if (key.Length > 0) stack.Peek().Attributes.Add(new KeyValuePair<string, string>(key, value));
                }
            }

            if (stack.Count > 0) result.Warnings.Add("닫히지 않은 요소가 " + stack.Count + "개 있습니다.");
            return result;
        }

        /// <summary>
        /// ATT 노드를 RVM 그룹에 연결합니다.
        /// 1순위: 루트부터의 이름 경로가 일치하는 경우, 2순위: 이름만 일치하는 경우(유일할 때).
        /// </summary>
        public static AttMatchResult Apply(AttFile att, RvmFile rvm)
        {
            var result = new AttMatchResult();

            var byPath = new Dictionary<string, RvmGroup>(StringComparer.Ordinal);
            var byName = new Dictionary<string, RvmGroup>(StringComparer.Ordinal); // 값이 null 이면 중복 이름
            foreach (var g in rvm.AllGroups)
            {
                string key = PathKey(g);
                if (!byPath.ContainsKey(key)) byPath[key] = g;
                string n = Normalize(g.Name);
                if (byName.ContainsKey(n)) byName[n] = null;
                else byName[n] = g;
            }

            var stack = new Stack<KeyValuePair<AttNode, string>>();
            for (int i = att.Roots.Count - 1; i >= 0; i--)
                stack.Push(new KeyValuePair<AttNode, string>(att.Roots[i], Normalize(att.Roots[i].Name)));

            while (stack.Count > 0)
            {
                var item = stack.Pop();
                var node = item.Key;
                string path = item.Value;

                RvmGroup g;
                if (byPath.TryGetValue(path, out g))
                {
                    g.Attributes.AddRange(node.Attributes);
                    result.Matched++;
                }
                else if (byName.TryGetValue(Normalize(node.Name), out g) && g != null)
                {
                    g.Attributes.AddRange(node.Attributes);
                    result.Matched++;
                    result.MatchedByNameOnly++;
                }
                else
                {
                    result.Unmatched++;
                    if (result.UnmatchedSamples.Count < 20) result.UnmatchedSamples.Add(path.Replace(PathSeparator, '/'));
                }

                for (int i = node.Children.Count - 1; i >= 0; i--)
                    stack.Push(new KeyValuePair<AttNode, string>(node.Children[i],
                        path + PathSeparator + Normalize(node.Children[i].Name)));
            }

            return result;
        }

        private static string PathKey(RvmGroup g)
            => g.Parent == null ? Normalize(g.Name) : PathKey(g.Parent) + PathSeparator + Normalize(g.Name);

        private static string Normalize(string name) => name.Trim().TrimStart('/');

        private static string HeaderValue(string header, string key)
        {
            int i = header.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            int s = i + key.Length;
            int e = header.IndexOf(',', s);
            string v = (e < 0 ? header.Substring(s) : header.Substring(s, e - s)).Trim();
            return v.Length > 0 ? v : null;
        }

        private static string Truncate(string s) => s.Length > 80 ? s.Substring(0, 80) + "…" : s;
    }
}
