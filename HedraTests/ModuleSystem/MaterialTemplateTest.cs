using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Hedra.Engine.ModuleSystem.Templates;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace HedraTests.ModuleSystem
{
    [TestFixture]
    public class MaterialTemplateTest
    {
        [Test]
        public void ColorsAreConvertedToLinear()
        {
            var color = MaterialTemplate.ParseColor("#FF8000");
            Assert.AreEqual(1f, color.X, .0001f);
            Assert.AreEqual(.2158f, color.Y, .001f);
            Assert.AreEqual(0f, color.Z, .0001f);
        }

        [Test]
        public void ModelKeepsItsColorsWhenNoneAreGiven()
        {
            Assert.AreEqual(Vector4.Zero, new MaterialTemplate { Shine = .5f }.Build(new Random(1)).Color);
        }

        [Test]
        public void SameSeedGivesTheSameColorAndEveryColorIsUsed()
        {
            var template = new MaterialTemplate { Colors = new[] { "FF0000", "00FF00", "0000FF" } };
            Assert.AreEqual(template.Build(new Random(7)).Color, template.Build(new Random(7)).Color);
            Assert.AreEqual(3, Enumerable.Range(0, 200).Select(i => template.Build(new Random(i)).Color).Distinct().Count());
        }

        [Test]
        public void MobMaterialsAreValid()
        {
            var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "Hedra/Modules/Mobs"))) root = root.Parent;
            Assert.NotNull(root);
            var materials = Directory.GetFiles(Path.Combine(root.FullName, "Hedra/Modules/Mobs"), "*.json")
                .Select(path => (Path: path, Material: JObject.Parse(File.ReadAllText(path)).SelectToken("$..Material")))
                .Where(pair => pair.Material != null).ToArray();
            Assert.IsNotEmpty(materials);
            foreach (var (path, json) in materials)
            {
                var material = json.ToObject<MaterialTemplate>().Build(new Random(1));
                foreach (var amount in new[] { material.Shine, material.Gel, material.Glow })
                    Assert.That(amount, Is.InRange(0f, 1f), path);
            }
        }
    }
}
