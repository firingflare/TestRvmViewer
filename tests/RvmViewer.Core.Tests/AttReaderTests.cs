using System.IO;
using RvmViewer.Core.Export;
using RvmViewer.Core.Parsing;
using Xunit;

namespace RvmViewer.Core.Tests
{
    public class AttReaderTests
    {
        private const string Sample =
            "CADC_Attributes_File v1.0 , start: NEW , end: END , name_end: := , sep: &end&\n" +
            "NEW /SITE\n" +
            "TYPE := SITE&end&\n" +
            "NEW /ZONE\n" +
            "TYPE := ZONE&end&Description := 배관 구역&end&\n" +
            "END\n" +
            "NEW /EQUI\n" +
            "TYPE := EQUI&end&\n" +
            "END\n" +
            "END\n";

        [Fact]
        public void Parses_nested_nodes_and_attributes()
        {
            var att = AttReader.Read(new StringReader(Sample));
            Assert.Empty(att.Warnings);
            Assert.Equal(3, att.NodeCount);
            var zone = att.Roots[0].Children[0];
            Assert.Equal("/ZONE", zone.Name);
            Assert.Equal(2, zone.Attributes.Count);
            Assert.Equal("배관 구역", zone.Attributes[1].Value);
        }

        [Fact]
        public void Applies_attributes_to_rvm_groups()
        {
            var rvm = new RvmReader().Read(new RvmWriter().Head().Modl()
                .Cntb("/SITE").Cntb("/ZONE").Cnte().Cntb("/EQUI").Cnte().Cnte().End().ToArray());
            var att = AttReader.Read(new StringReader(Sample));

            var result = AttReader.Apply(att, rvm);

            Assert.Equal(3, result.Matched);
            Assert.Equal(0, result.Unmatched);
            Assert.Contains(rvm.AllGroups[1].Attributes, kv => kv.Key == "Description");
        }
    }
}
