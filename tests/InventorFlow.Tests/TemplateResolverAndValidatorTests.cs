using System.Collections.Generic;
using InventorFlow.Contracts;
using InventorFlow.Core;
using Xunit;

namespace InventorFlow.Tests
{
    public class TemplateResolverAndValidatorTests
    {
        [Fact]
        public void ResolveSafeOutputPath_PreservesDriveAndDirectories_SanitizesPartTokens()
        {
            DocumentInfo doc = new DocumentInfo
            {
                FilePath = "D:\\Projects\\Frame\\Bracket-01.ipt",
                DocumentKind = DocumentKind.Part,
                PartNumber = "PN:100/A",
                Material = "SUS*304",
                ThicknessMm = 3.5,
                Revision = "R02"
            };

            Dictionary<string, string> vars = new Dictionary<string, string>
            {
                { "outputDir", "{FileDir}\\Release" }
            };

            string resolved = TemplateResolver.ResolveSafeOutputPath(
                "{outputDir}\\DXF\\{PartNumber}_{Material}_{Thickness}mm.dxf",
                doc,
                vars);

            Assert.Equal("D:\\Projects\\Frame\\Release\\DXF\\PN_100_A_SUS_304_3.5mm.dxf", resolved);
        }

        [Fact]
        public void ValidateEntryText_DetectsUnknownActionAndMissingOutputPath()
        {
            string badJson = "{\"Steps\":[{\"Order\":1,\"Name\":\"BadStep\",\"ActionType\":\"UnknownMagic\",\"Parameters\":{}},{\"Order\":2,\"Name\":\"MissingOut\",\"ActionType\":\"ExportStep\",\"Parameters\":{}}]}";
            ValidationResult res = ScenarioValidator.ValidateEntryText(ScenarioEngineType.JsonWorkflow, badJson);

            Assert.False(res.IsValid);
            Assert.Equal(2, res.Errors.Count);
        }

        [Fact]
        public void ValidateEntryText_AcceptsValidWorkflow()
        {
            string okJson = "{\"Steps\":[{\"Order\":1,\"Name\":\"SaveStep\",\"ActionType\":\"Save\",\"Parameters\":{}}]}";
            ValidationResult res = ScenarioValidator.ValidateEntryText(ScenarioEngineType.JsonWorkflow, okJson);

            Assert.True(res.IsValid);
            Assert.Empty(res.Errors);
        }
    }
}
