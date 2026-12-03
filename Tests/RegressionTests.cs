using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Application;

namespace AutoCADFoundations.Tests
{
    public sealed class RegressionTestCommands
    {
        [CommandMethod("KRFOUNDTESTS")]
        public void Run()
        {
            string work = Environment.GetEnvironmentVariable("KRFOUND_TEST_WORK");
            if (string.IsNullOrWhiteSpace(work))
                work = Path.Combine(Directory.GetCurrentDirectory(), ".work");
            Directory.CreateDirectory(work);

            var suite = new RegressionSuite();
            string resultsPath = Path.Combine(work, "results.txt");
            try
            {
                suite.Run();
                File.WriteAllText(resultsPath, suite.Report.ToString(), Encoding.UTF8);
                File.WriteAllText(Path.Combine(work, "passed.flag"), "PASS", Encoding.ASCII);
                AcApplication.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
                    "\nAll AutoCAD Foundations regression tests passed.\n");
            }
            catch (System.Exception error)
            {
                suite.Report.AppendLine("UNHANDLED: " + error);
                File.WriteAllText(resultsPath, suite.Report.ToString(), Encoding.UTF8);
                throw;
            }
        }
    }

    internal sealed class RegressionSuite
    {
        private TestPaths _paths;

        internal StringBuilder Report { get; } = new StringBuilder();

        internal void Run()
        {
            _paths = TestPaths.Load();
            RunCase("Label normalization", TestLabelNormalization);
            RunCase("Foundation defaults", TestFoundationDefaults);
            RunCase("GXR sections and slabs", TestGxr);
            RunCase("NKL block 1 selection and slabs", TestNkl1);
            RunCase("NKL block 2 labels and section coverage", TestNkl2);
            RunCase("BZV sections, slabs and piles", TestBzv);
            RunCase("PTR direct labels and small scale", TestPtr);
            Report.AppendLine("PASS: 7 test groups.");
        }

        private void RunCase(string name, Action test)
        {
            try
            {
                test();
                Report.AppendLine("PASS: " + name);
            }
            catch (System.Exception error)
            {
                Report.AppendLine("FAIL: " + name + ": " + error.Message);
                throw;
            }
        }

        private void TestLabelNormalization()
        {
            Equal("28", BoreholeReader.NormalizeName("Скв. 28"), "Dotted label");
            Equal("28", BoreholeReader.NormalizeName("Скв28"), "Compact label");
            Equal("28", BoreholeReader.NormalizeName("Скважина 28"), "Full label");
            Equal("ТСЗ-21", BoreholeReader.NormalizeName("Скв,ТСЗ-21"), "Comma label");
            Equal("7", BoreholeReader.NormalizeName("Скв-7"), "Hyphenated label");
            Equal("5", BoreholeReader.NormalizeName("Скв-5"), "Hyphenated label 5");
            Equal("25", BoreholeReader.NormalizeName("Скв-25"), "Hyphenated label 25");
            Equal("ТСЗ-21", BoreholeReader.NormalizeName("ТСЗ-21"), "Full borehole name");
            Equal("21", BoreholeReader.NormalizeName("21"), "Short borehole name");
        }

        private static void TestFoundationDefaults()
        {
            var data = new FoundationData();
            Near(100.0, data.CapBottom, 1e-9, "Default cap bottom");
            Near(data.CapBottom + 0.5, data.PileTop, 1e-9, "Default pile top");
            Near(data.PileTop - 10.0, data.PileBottom, 1e-9, "Default pile bottom");

            using (var dialog = new FoundationDialog(null))
            {
                SetDialogText(dialog, "_capBottom", "160");
                Near(160.5, DialogLevel(dialog, "_pileTop"), 1e-9, "Automatic pile top");
                Near(150.5, DialogLevel(dialog, "_pileBottom"), 1e-9, "Automatic pile bottom");

                SetDialogText(dialog, "_pileTop", "161,25");
                SetDialogText(dialog, "_capBottom", "170");
                Near(161.25, DialogLevel(dialog, "_pileTop"), 1e-9, "Manual pile top preserved");
                Near(151.25, DialogLevel(dialog, "_pileBottom"), 1e-9,
                    "Automatic bottom follows manual top");

                SetDialogText(dialog, "_boreholes", "1,2");
                AcceptDialog(dialog);
                Check(dialog.Data != null && !dialog.Data.PileTopAutomatic && dialog.Data.PileBottomAutomatic,
                    "Pile input state saved");

                using (var restored = new FoundationDialog(dialog.Data))
                {
                    SetDialogText(restored, "_capBottom", "180");
                    Near(161.25, DialogLevel(restored, "_pileTop"), 1e-9,
                        "Restored manual pile top preserved");
                    Near(151.25, DialogLevel(restored, "_pileBottom"), 1e-9,
                        "Restored automatic pile bottom preserved");

                    SetDialogText(restored, "_pileBottom", "149,75");
                    SetDialogText(restored, "_capBottom", "190");
                    Near(161.25, DialogLevel(restored, "_pileTop"), 1e-9,
                        "Manual top remains independent");
                    Near(149.75, DialogLevel(restored, "_pileBottom"), 1e-9,
                        "Manual bottom remains independent");
                    AcceptDialog(restored);
                    Check(restored.Data != null && !restored.Data.PileTopAutomatic &&
                        !restored.Data.PileBottomAutomatic, "Both manual pile values saved");

                    using (var manual = new FoundationDialog(restored.Data))
                    {
                        SetDialogText(manual, "_capBottom", "200");
                        Near(161.25, DialogLevel(manual, "_pileTop"), 1e-9,
                            "Reopened manual top preserved");
                        Near(149.75, DialogLevel(manual, "_pileBottom"), 1e-9,
                            "Reopened manual bottom preserved");
                    }
                }
            }

            using (var dialog = new FoundationDialog(null))
            {
                SetDialogText(dialog, "_pileBottom", "88,8");
                SetDialogText(dialog, "_capBottom", "120");
                Near(120.5, DialogLevel(dialog, "_pileTop"), 1e-9,
                    "Automatic top with manual bottom");
                Near(88.8, DialogLevel(dialog, "_pileBottom"), 1e-9,
                    "Manual bottom with automatic top");
            }
        }

        private static void SetDialogText(FoundationDialog dialog, string fieldName, string value)
        {
            object control = DialogControl(dialog, fieldName);
            control.GetType().GetProperty("Text").SetValue(control, value);
        }

        private static double DialogLevel(FoundationDialog dialog, string fieldName)
        {
            object control = DialogControl(dialog, fieldName);
            return TextValues.ParseLevel((string)control.GetType().GetProperty("Text").GetValue(control));
        }

        private static object DialogControl(FoundationDialog dialog, string fieldName)
        {
            FieldInfo field = typeof(FoundationDialog).GetField(
                fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
                throw new InvalidOperationException("Dialog field not found: " + fieldName);
            return field.GetValue(dialog);
        }

        private static void AcceptDialog(FoundationDialog dialog)
        {
            MethodInfo accept = typeof(FoundationDialog).GetMethod(
                "Accept", BindingFlags.Instance | BindingFlags.NonPublic);
            accept.Invoke(dialog, new object[] { null, EventArgs.Empty });
        }

        private void TestGxr()
        {
            using (Database database = OpenSource(_paths.Template))
            {
                List<ScaleMark> marks = ScaleReader.Read(database);
                List<SectionScale> scales = ScaleReader.ReadAll(marks);
                Equal(714, marks.Count, "GXR scale marks");
                Equal(17, scales.Count, "GXR scales");
                SequenceEqual(
                    new[] { "3", "2", "1", "17", "16", "15", "11" },
                    BoreholeReader.Read(database, marks, scales[0]).Select(b => b.NormalizedName),
                    "GXR first section");

                List<SectionScale> selected = BoreholeReader.DetectScales(database, marks, "1,2,3");
                Equal(4, selected.Count, "GXR repeated sections");
                var missingByScale = new List<List<string>>();
                foreach (SectionScale scale in selected)
                {
                    Near(1000.0, scale.UnitsPerMetre, 1e-9, "GXR units per metre");
                    List<Borehole> boreholes = BoreholeReader.Select(
                        database, marks, scale, "1,2,3", out List<string> missing);
                    Equal(3, boreholes.Count, "GXR selected boreholes");
                    missingByScale.Add(missing);
                }
                Equal(0, BoreholeReader.MissingOnAllScales(missingByScale).Count, "GXR missing boreholes");
                DrawAndVerify(database, marks, "1,2,3", "TEST_GXR", false, 1.0);
            }
        }

        private void TestNkl1()
        {
            using (Database database = OpenSource(_paths.Nkl1))
            {
                List<ScaleMark> marks = ScaleReader.Read(database);
                List<SectionScale> scales = ScaleReader.ReadAll(marks);
                Equal(239, marks.Count, "NKL1 scale marks");
                Equal(6, scales.Count, "NKL1 scales");

                List<SectionScale> selected = BoreholeReader.DetectScales(database, marks, "21,19,23");
                Equal(2, selected.Count, "NKL1 split sections");
                var missingByScale = new List<List<string>>();
                foreach (SectionScale scale in selected)
                {
                    Near(100.0, scale.UnitsPerMetre, 1e-9, "NKL1 units per metre");
                    List<Borehole> boreholes = BoreholeReader.Select(
                        database, marks, scale, "21,19,23", out List<string> missing);
                    Equal(2, boreholes.Count, "NKL1 selected boreholes");
                    missingByScale.Add(missing);
                }
                Equal(0, BoreholeReader.MissingOnAllScales(missingByScale).Count, "NKL1 missing on all scales");

                bool commonSectionError = false;
                try
                {
                    BoreholeReader.DetectScales(database, marks, "17,23");
                }
                catch (InvalidOperationException error)
                {
                    commonSectionError = error.Message.Contains("Не найден общий разрез");
                }
                Check(commonSectionError, "NKL1 missing common section error");

                List<SectionScale> bridged = BoreholeReader.DetectScales(database, marks, "17,23,25");
                Equal(2, bridged.Count, "NKL1 bridged sections");
                foreach (SectionScale scale in bridged)
                {
                    List<Borehole> boreholes = BoreholeReader.Select(
                        database, marks, scale, "17,23,25", out _);
                    Equal(2, boreholes.Count, "NKL1 bridged boreholes");
                }
                DrawAndVerify(database, marks, "21,19,23", "TEST_NKL1", false, 0.1);
            }
        }

        private void TestNkl2()
        {
            using (Database database = OpenSource(_paths.Nkl2))
            {
                List<ScaleMark> marks = ScaleReader.Read(database);
                List<SectionScale> scales = ScaleReader.ReadAll(marks);
                Equal(310, marks.Count, "NKL2 scale marks");
                Equal(8, scales.Count, "NKL2 scales");

                List<SectionScale> pair525 = BoreholeReader.DetectScales(database, marks, "5,25");
                Equal(1, pair525.Count, "NKL2 5-25 section");
                SequenceEqual(new[] { "ТСЗ-5", "ТСЗ-25" }, BoreholeReader.Select(
                    database, marks, pair525[0], "5,25", out _).Select(b => b.NormalizedName),
                    "NKL2 5-25 pair");
                DrawAndVerify(database, marks, "5,25", "TEST_NKL2_5_25", false, 0.1);

                List<SectionScale> combined = BoreholeReader.DetectScales(database, marks, "1,6,10,5,25");
                Equal(4, combined.Count, "NKL2 combined sections");
                var combinedMissing = new List<List<string>>();
                SectionScale scale525 = combined.Single(scale => Math.Abs(scale.X - 16007.962) < 0.001);
                SequenceEqual(new[] { "ТСЗ-5", "ТСЗ-25" }, BoreholeReader.Select(
                    database, marks, scale525, "1,6,10,5,25", out List<string> missing)
                    .Select(b => b.NormalizedName), "NKL2 combined 5-25");
                combinedMissing.Add(missing);
                SectionScale scale1025 = combined.Single(scale => Math.Abs(scale.X - 11321.236) < 0.001);
                SequenceEqual(new[] { "ТСЗ-10", "ТСЗ-25" }, BoreholeReader.Select(
                    database, marks, scale1025, "1,6,10,5,25", out missing)
                    .Select(b => b.NormalizedName), "NKL2 combined 10-25");
                combinedMissing.Add(missing);
                SectionScale scale610 = combined.Single(scale => Math.Abs(scale.X - 13937.870) < 0.001);
                SequenceEqual(new[] { "ТСЗ-6", "ТСЗ-10" }, BoreholeReader.Select(
                    database, marks, scale610, "1,6,10,5,25", out missing)
                    .Select(b => b.NormalizedName), "NKL2 combined 6-10");
                combinedMissing.Add(missing);
                SectionScale scale651 = combined.Single(scale => Math.Abs(scale.X - 3519.763) < 0.001);
                SequenceEqual(new[] { "ТСЗ-6", "ТСЗ-5", "ТСЗ-1" }, BoreholeReader.Select(
                    database, marks, scale651, "1,6,10,5,25", out missing)
                    .Select(b => b.NormalizedName), "NKL2 combined 6-5-1");
                combinedMissing.Add(missing);
                Equal(0, BoreholeReader.MissingOnAllScales(combinedMissing).Count,
                    "NKL2 combined missing on all scales");
                DrawAndVerify(database, marks, "1,6,10,5,25", "TEST_NKL2_COMBINED", false, 0.1);

                List<SectionScale> direct = BoreholeReader.DetectScales(database, marks, "7,21");
                Equal(1, direct.Count, "NKL2 direct section");
                List<Borehole> directBoreholes = BoreholeReader.Select(
                    database, marks, direct[0], "7,21", out List<string> directMissing);
                Equal(0, directMissing.Count, "NKL2 direct missing");
                SequenceEqual(new[] { "7", "ТСЗ-21" },
                    directBoreholes.Select(b => b.NormalizedName), "NKL2 direct pair");

                List<SectionScale> withIntermediate = BoreholeReader.DetectScales(database, marks, "7,28,21");
                Equal(1, withIntermediate.Count, "NKL2 intermediate section");
                List<Borehole> intermediateBoreholes = BoreholeReader.Select(
                    database, marks, withIntermediate[0], "7,28,21", out List<string> intermediateMissing);
                Equal(0, intermediateMissing.Count, "NKL2 intermediate missing");
                SequenceEqual(new[] { "7", "ТСЗ-28", "ТСЗ-21" },
                    intermediateBoreholes.Select(b => b.NormalizedName), "NKL2 intermediate pairs");

                List<SectionScale> adjacent = BoreholeReader.DetectScales(database, marks, "3,21,27,23,24");
                Equal(1, adjacent.Count, "NKL2 adjacent section");
                Equal(5, BoreholeReader.Select(database, marks, adjacent[0], "3,21,27,23,24", out _).Count,
                    "NKL2 adjacent boreholes");
                DrawAndVerify(database, marks, "7,21", "TEST_NKL2", false, 0.1);
            }
        }

        private void TestBzv()
        {
            using (Database database = OpenSource(_paths.Bzv))
            {
                List<ScaleMark> marks = ScaleReader.Read(database);
                List<SectionScale> scales = ScaleReader.ReadAll(marks);
                Equal(253, marks.Count, "BZV scale marks");
                Equal(13, scales.Count, "BZV scales");
                Check(scales.All(scale => Math.Abs(scale.UnitsPerMetre - 1000.0) < 1e-9),
                    "BZV units per metre");
                SequenceEqual(new[] { "28", "29", "15", "16" },
                    BoreholeReader.Read(database, marks, scales[0]).Select(b => b.NormalizedName),
                    "BZV first section");

                List<SectionScale> single = BoreholeReader.DetectScales(database, marks, "28,29,15,16");
                Equal(1, single.Count, "BZV single section");
                Equal(4, BoreholeReader.Select(database, marks, single[0], "28,29,15,16", out _).Count,
                    "BZV single section boreholes");

                List<SectionScale> repeated = BoreholeReader.DetectScales(
                    database, marks, "6,7,25,20,21,19,29");
                Equal(2, repeated.Count, "BZV repeated sections");
                foreach (SectionScale scale in repeated)
                    Equal(7, BoreholeReader.Select(database, marks, scale, "6,7,25,20,21,19,29", out _).Count,
                        "BZV repeated section boreholes");
                DrawAndVerify(database, marks, "28,29", "TEST_BZV", true, 1.0);
                SetPileLayerColor(30);
                DrawAndVerify(database, marks, "28,29", "TEST_BZV_EXISTING", true, 1.0, 30);
            }
        }

        private void TestPtr()
        {
            using (Database database = OpenSource(_paths.Ptr))
            {
                List<ScaleMark> marks = ScaleReader.Read(database);
                List<SectionScale> scales = ScaleReader.ReadAll(marks);
                Equal(149, marks.Count, "PTR scale marks");
                Equal(4, scales.Count, "PTR scales");
                Check(scales.All(scale => Math.Abs(scale.UnitsPerMetre - 10.0) < 1e-9),
                    "PTR units per metre");
                SequenceEqual(new[] { "1", "3", "4", "6", "7" },
                    BoreholeReader.Read(database, marks, scales[0]).Select(b => b.NormalizedName),
                    "PTR first section");

                List<SectionScale> direct = BoreholeReader.DetectScales(database, marks, "1,2");
                Equal(1, direct.Count, "PTR 1-2 section");
                List<Borehole> directBoreholes = BoreholeReader.Select(
                    database, marks, direct[0], "1,2", out List<string> missing);
                Equal(0, missing.Count, "PTR 1-2 missing");
                SequenceEqual(new[] { "1", "2" },
                    directBoreholes.Select(b => b.NormalizedName), "PTR 1-2 pair");

                List<SectionScale> second = BoreholeReader.DetectScales(database, marks, "7,8");
                Equal(1, second.Count, "PTR 7-8 section");
                Equal(2, BoreholeReader.Select(database, marks, second[0], "7,8", out _).Count,
                    "PTR 7-8 pair");
                DrawAndVerify(database, marks, "1,2", "TEST_PTR", false, 0.01);
            }
        }

        private void DrawAndVerify(
            Database source,
            List<ScaleMark> marks,
            string requestedNames,
            string sectionName,
            bool drawPiles,
            double expectedScale,
            int expectedPileColor = FoundationLayers.PileColorIndex)
        {
            Document document = AcApplication.DocumentManager.MdiActiveDocument;
            int pilesBefore = CountPiles(document.Database);
            int expectedCaps = 0;
            var expectedTitles = new HashSet<string>(StringComparer.Ordinal);
            using (document.LockDocument())
            using (TemplateBlocks template = TemplateBlocks.Open(_paths.Template))
            {
                var drawer = new FoundationDrawer(document, template);
                List<SectionScale> scales = BoreholeReader.DetectScales(source, marks, requestedNames);
                foreach (SectionScale scale in scales)
                {
                    List<Borehole> boreholes = BoreholeReader.Select(
                        source, marks, scale, requestedNames, out _);
                    var data = new FoundationData
                    {
                        Name = sectionName,
                        CapBottom = scale.MinimumLevel + 1.0,
                        CapThickness = 1.2,
                        PreparationThickness = 0.2,
                        DrawPiles = drawPiles,
                        PileSize = 300
                    };
                    data.PileTop = data.CapTop;
                    data.PileBottom = data.PileTop - 8.0;
                    expectedTitles.Add($"{sectionName} {TextValues.FormatLevel(data.CapBottom)}м");
                    for (int index = 1; index < boreholes.Count; index++)
                    {
                        drawer.Draw(data, boreholes[index - 1].X, boreholes[index].X, scale);
                        expectedCaps++;
                    }
                }
            }

            string capLayer = FoundationLayers.CapLayer(sectionName);
            int caps = 0;
            int titles = 0;
            using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
            {
                var blockTable = (BlockTable)transaction.GetObject(document.Database.BlockTableId, OpenMode.ForRead);
                var modelSpace = (BlockTableRecord)transaction.GetObject(
                    blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId id in modelSpace)
                {
                    DBObject item = transaction.GetObject(id, OpenMode.ForRead);
                    if (!(item is Entity entity) || entity.Layer != capLayer)
                        continue;
                    if (item is BlockReference block)
                    {
                        caps++;
                        Near(expectedScale, block.ScaleFactors.X, 1e-9, sectionName + " cap scale");
                    }
                    if (item is DBText text && text.TextString.StartsWith(sectionName + " ", StringComparison.Ordinal))
                    {
                        Check(expectedTitles.Contains(text.TextString),
                            sectionName + " title uses cap bottom: " + text.TextString);
                        titles++;
                    }
                }
                transaction.Commit();
            }
            Equal(expectedCaps, caps, sectionName + " cap count");
            Equal(expectedCaps, titles, sectionName + " title count");
            Equal(drawPiles ? expectedCaps : 0, CountPiles(document.Database) - pilesBefore,
                sectionName + " pile count");
            if (drawPiles)
                VerifyPileLayer(document.Database, expectedPileColor);
        }

        private static int CountPiles(Database database)
        {
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                var blockTable = (BlockTable)transaction.GetObject(database.BlockTableId, OpenMode.ForRead);
                var modelSpace = (BlockTableRecord)transaction.GetObject(
                    blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                int count = modelSpace.Cast<ObjectId>()
                    .Select(id => transaction.GetObject(id, OpenMode.ForRead))
                    .Count(item => item is BlockReference block && block.Layer == FoundationLayers.Pile);
                transaction.Commit();
                return count;
            }
        }

        private static void SetPileLayerColor(short colorIndex)
        {
            Database database = AcApplication.DocumentManager.MdiActiveDocument.Database;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                var layers = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForWrite);
                var layer = (LayerTableRecord)transaction.GetObject(
                    layers[FoundationLayers.Pile], OpenMode.ForWrite);
                layer.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
                transaction.Commit();
            }
        }

        private static void VerifyPileLayer(Database database, int expectedColor)
        {
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                var layers = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
                Check(layers.Has(FoundationLayers.Pile), "Pile layer exists");
                var layer = (LayerTableRecord)transaction.GetObject(
                    layers[FoundationLayers.Pile], OpenMode.ForRead);
                Equal(expectedColor, layer.Color.ColorIndex, "Pile layer ACI color");
                transaction.Commit();
            }
        }

        private static Database OpenSource(string path)
        {
            var database = new Database(false, true);
            Database previous = HostApplicationServices.WorkingDatabase;
            try
            {
                HostApplicationServices.WorkingDatabase = database;
                database.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, false, null);
                database.CloseInput(true);
                return database;
            }
            catch
            {
                database.Dispose();
                throw;
            }
            finally
            {
                HostApplicationServices.WorkingDatabase = previous;
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"{message}: expected {expected}, actual {actual}");
        }

        private static void Near(double expected, double actual, double tolerance, string message)
        {
            if (Math.Abs(expected - actual) > tolerance)
                throw new InvalidOperationException($"{message}: expected {expected}, actual {actual}");
        }

        private static void SequenceEqual(IEnumerable<string> expected, IEnumerable<string> actual, string message)
        {
            string expectedText = string.Join(",", expected);
            string actualText = string.Join(",", actual);
            if (expectedText != actualText)
                throw new InvalidOperationException($"{message}: expected {expectedText}, actual {actualText}");
        }
    }

    internal sealed class TestPaths
    {
        internal string Template { get; private set; }
        internal string Nkl1 { get; private set; }
        internal string Nkl2 { get; private set; }
        internal string Bzv { get; private set; }
        internal string Ptr { get; private set; }

        internal static TestPaths Load()
        {
            string configurationPath = Environment.GetEnvironmentVariable("KRFOUND_TEST_PATHS");
            if (string.IsNullOrWhiteSpace(configurationPath))
            {
                string assemblyDirectory = Path.GetDirectoryName(typeof(TestPaths).Assembly.Location);
                configurationPath = Path.GetFullPath(Path.Combine(
                    assemblyDirectory, "..", "..", "..", "test-paths.local.txt"));
            }
            if (!File.Exists(configurationPath))
                throw new InvalidOperationException(
                    "Create Tests/test-paths.local.txt from Tests/test-paths.local.example.txt.");

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(configurationPath, Encoding.UTF8))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
                    continue;
                int separator = trimmed.IndexOf('=');
                if (separator <= 0)
                    throw new InvalidOperationException("Invalid line in the local test paths configuration.");
                values[trimmed.Substring(0, separator).Trim()] = trimmed.Substring(separator + 1).Trim();
            }

            var paths = new TestPaths
            {
                Template = GetRequired(values, "Template"),
                Nkl1 = GetRequired(values, "Nkl1"),
                Nkl2 = GetRequired(values, "Nkl2"),
                Bzv = GetRequired(values, "Bzv"),
                Ptr = GetRequired(values, "Ptr")
            };
            Validate(paths.Template, "Template");
            Validate(paths.Nkl1, "Nkl1");
            Validate(paths.Nkl2, "Nkl2");
            Validate(paths.Bzv, "Bzv");
            Validate(paths.Ptr, "Ptr");
            return paths;
        }

        private static string GetRequired(IReadOnlyDictionary<string, string> values, string key)
        {
            if (!values.TryGetValue(key, out string value) || value.Length == 0)
                throw new InvalidOperationException($"Missing '{key}' in the local test paths configuration.");
            return value;
        }

        private static void Validate(string path, string key)
        {
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                return;
            if (!File.Exists(path))
                throw new InvalidOperationException($"Test DWG for '{key}' was not found. Check the local configuration.");
        }
    }
}
