using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace AutoCADFoundations
{
    internal static class FoundationLayers
    {
        public const string Pile = "КР_Сваи";
        public const string TemplatePile = "КР_Сваи_21";
        public const short PileColorIndex = 114;
        public static readonly IReadOnlyList<Color> CapColors = new[]
        {
            Color.FromRgb(0, 176, 80),
            Color.FromRgb(0, 174, 239),
            Color.FromRgb(236, 0, 140),
            Color.FromRgb(247, 148, 29),
            Color.FromRgb(84, 90, 200),
            Color.FromRgb(255, 205, 0),
            Color.FromRgb(237, 28, 36),
            Color.FromRgb(146, 39, 143),
            Color.FromRgb(0, 150, 136),
            Color.FromRgb(255, 105, 180)
        };
        public static readonly IReadOnlyDictionary<string, string> Caps = new Dictionary<string, string>
        {
            { "С1", "КР_Ростверки_С1" },
            { "С2", "КР_Ростверки_С2" },
            { "ДОО", "КР_Ростверки_ДОО" }
        };

        public static string CapLayer(string sectionName)
        {
            string sanitized = Regex.Replace(sectionName.Trim(), @"[.<>/\\"":;?*|,=`\s]", "_");
            sanitized = Regex.Replace(sanitized, "_+", "_").Trim('_');
            if (sanitized.Length == 0)
                throw new InvalidOperationException("Название секции не подходит для создания слоя.");
            return "КР_Ростверки_" + sanitized;
        }
    }

    internal static class BlockReferenceNames
    {
        public static string Effective(Transaction transaction, BlockReference block)
        {
            if (!block.IsDynamicBlock)
                return block.Name;
            var definition = (BlockTableRecord)transaction.GetObject(block.DynamicBlockTableRecord, OpenMode.ForRead);
            return definition.Name;
        }
    }

    internal sealed class TemplateBlocks : IDisposable
    {
        private readonly Database _database;
        private readonly Dictionary<string, ObjectId> _sources = new Dictionary<string, ObjectId>();
        private ObjectId _capDefinition;

        private TemplateBlocks(Database database)
        {
            _database = database;
        }

        public static TemplateBlocks Open(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Не найден DWG-образец.", path);

            var database = new Database(false, true);
            Database previous = HostApplicationServices.WorkingDatabase;
            try
            {
                HostApplicationServices.WorkingDatabase = database;
                database.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, false, null);
                database.CloseInput(true);
                var result = new TemplateBlocks(database);
                result.LoadSources();
                return result;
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

        private void LoadSources()
        {
            using (Transaction transaction = _database.TransactionManager.StartTransaction())
            {
                var blockTable = (BlockTable)transaction.GetObject(_database.BlockTableId, OpenMode.ForRead);
                var modelSpace = (BlockTableRecord)transaction.GetObject(
                    blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId id in modelSpace)
                {
                    if (!(transaction.GetObject(id, OpenMode.ForRead) is BlockReference block))
                        continue;
                    string effectiveName = BlockReferenceNames.Effective(transaction, block);
                    if (effectiveName == "Свая" && block.Layer == FoundationLayers.TemplatePile && !_sources.ContainsKey("Свая"))
                        _sources.Add("Свая", id);
                    foreach (KeyValuePair<string, string> pair in FoundationLayers.Caps)
                    {
                        if (effectiveName == "Ростверк" && block.Layer == pair.Value && !_sources.ContainsKey(pair.Key))
                        {
                            _sources.Add(pair.Key, id);
                            _capDefinition = blockTable[effectiveName];
                        }
                    }
                }
                transaction.Commit();
            }

            if (!_sources.ContainsKey("Свая") || FoundationLayers.Caps.Keys.Any(kind => !_sources.ContainsKey(kind)))
                throw new InvalidOperationException("В DWG-образце не найдены все исходные блоки свай и ростверков.");
        }

        public ObjectId CloneTo(ObjectId sourceKey, ObjectId targetOwner)
        {
            var ids = new ObjectIdCollection { sourceKey };
            using (var mapping = new IdMapping())
            {
                _database.WblockCloneObjects(ids, targetOwner, mapping, DuplicateRecordCloning.Ignore, false);
                return mapping[sourceKey].Value;
            }
        }

        public ObjectId Source(string kind)
        {
            return _sources[kind];
        }

        public ObjectId CloneCapDefinition(
            Transaction targetTransaction,
            Database targetDatabase,
            double preparationMillimetres)
        {
            string suffix = preparationMillimetres.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', '_');
            string name = "Ростверк_Подготовка_" + suffix;
            var targetTable = (BlockTable)targetTransaction.GetObject(targetDatabase.BlockTableId, OpenMode.ForRead);
            if (targetTable.Has(name))
                return targetTable[name];

            var ids = new ObjectIdCollection { _capDefinition };
            ObjectId clonedId;
            using (var mapping = new IdMapping())
            {
                _database.WblockCloneObjects(
                    ids, targetDatabase.BlockTableId, mapping, DuplicateRecordCloning.MangleName, false);
                clonedId = mapping[_capDefinition].Value;
            }

            var definition = (BlockTableRecord)targetTransaction.GetObject(clonedId, OpenMode.ForWrite);
            definition.Name = name;
            bool preparationFound = false;
            foreach (ObjectId id in definition)
            {
                var polyline = targetTransaction.GetObject(id, OpenMode.ForRead) as Polyline;
                if (polyline == null || polyline.NumberOfVertices != 4)
                    continue;
                double minY = Enumerable.Range(0, polyline.NumberOfVertices)
                    .Min(index => polyline.GetPoint2dAt(index).Y);
                double maxY = Enumerable.Range(0, polyline.NumberOfVertices)
                    .Max(index => polyline.GetPoint2dAt(index).Y);
                if (Math.Abs(minY + 240.0) > 0.001 || Math.Abs(maxY) > 0.001)
                    continue;

                polyline.UpgradeOpen();
                for (int index = 0; index < polyline.NumberOfVertices; index++)
                {
                    Point2d point = polyline.GetPoint2dAt(index);
                    if (Math.Abs(point.Y - minY) < 0.001)
                        polyline.SetPointAt(index, new Point2d(point.X, -preparationMillimetres));
                }
                preparationFound = true;
                break;
            }
            if (!preparationFound)
                throw new InvalidOperationException("В блоке ростверка не найден контур подготовки.");
            return clonedId;
        }

        public void Dispose()
        {
            _database.Dispose();
        }
    }

    internal sealed class FoundationDrawer
    {
        private readonly Document _document;
        private readonly TemplateBlocks _template;
        private readonly Dictionary<double, ObjectId> _capDefinitions = new Dictionary<double, ObjectId>();

        public FoundationDrawer(Document document, TemplateBlocks template)
        {
            _document = document;
            _template = template;
        }

        public void Draw(FoundationData data, double left, double right, SectionScale scale)
        {
            if (Math.Abs(left - right) < 1e-9)
                throw new InvalidOperationException("Левая и правая границы ростверка совпадают.");
            if (right < left)
            {
                double temporary = left;
                left = right;
                right = temporary;
            }

            double width = right - left;
            var created = new List<ObjectId>();
            ObjectId pileId = ObjectId.Null;
            try
            {
                using (Transaction transaction = _document.Database.TransactionManager.StartTransaction())
                {
                    var modelSpace = (BlockTableRecord)transaction.GetObject(
                        _document.Database.CurrentSpaceId, OpenMode.ForWrite);

                    string capLayer = FoundationLayers.CapLayer(data.Name);
                    EnsureLayer(transaction, _document.Database, capLayer);
                    double preparationMillimetres = Math.Round(data.PreparationThickness * 1000.0, 3);
                    if (!_capDefinitions.TryGetValue(preparationMillimetres, out ObjectId capDefinitionId))
                    {
                        capDefinitionId = _template.CloneCapDefinition(
                            transaction, _document.Database, preparationMillimetres);
                        _capDefinitions.Add(preparationMillimetres, capDefinitionId);
                    }
                    var cap = new BlockReference(
                        new Point3d(left, scale.Y(data.CapBottom), 0), capDefinitionId)
                    {
                        Layer = capLayer
                    };
                    modelSpace.AppendEntity(cap);
                    transaction.AddNewlyCreatedDBObject(cap, true);
                    created.Add(cap.ObjectId);
                    double capThickness = scale.Height(data.CapTop, data.CapBottom);
                    double capScale = scale.UnitsPerMetre / 1000.0;
                    SetDynamic(cap, "Длина", width / capScale);
                    SetDynamic(cap, "Толщина", capThickness / capScale);
                    cap.ScaleFactors = new Scale3d(capScale, capScale, capScale);
                    cap.RecordGraphicsModified(true);

                    if (data.DrawPiles)
                    {
                        EnsureLayer(transaction, _document.Database, FoundationLayers.Pile,
                            FoundationLayers.PileColorIndex);
                        pileId = _template.CloneTo(_template.Source("Свая"), modelSpace.ObjectId);
                        created.Add(pileId);
                        var pile = (BlockReference)transaction.GetObject(pileId, OpenMode.ForWrite);
                        pile.Position = new Point3d(left, scale.Y(data.PileTop), 0);
                        pile.Layer = FoundationLayers.Pile;
                        double pileScale = scale.UnitsPerMetre / 1000.0;
                        SetDynamic(pile, "Длина", scale.Height(data.PileTop, data.PileBottom) / pileScale);
                        SetDynamic(pile, "Диаметр(Ширина)", data.PileSize);
                        SetDynamic(pile, "Расстояние1", width / pileScale);
                        pile.ScaleFactors = new Scale3d(pileScale, pileScale, pileScale);
                        pile.RecordGraphicsModified(true);
                    }
                    transaction.Commit();
                }

                _document.Editor.Regen();

                using (Transaction transaction = _document.Database.TransactionManager.StartTransaction())
                {
                    var modelSpace = (BlockTableRecord)transaction.GetObject(
                        _document.Database.CurrentSpaceId, OpenMode.ForWrite);
                    if (data.DrawPiles)
                    {
                        var pile = (BlockReference)transaction.GetObject(pileId, OpenMode.ForWrite);
                        GetGeometryBounds(pile, out double minX, out double maxX);
                        double pileX = pile.Position.X + left + (width - (maxX - minX)) / 2.0 - minX;
                        pile.Position = new Point3d(pileX, scale.Y(data.PileTop), 0);
                        pile.RecordGraphicsModified(true);
                    }
                    AddAnnotations(transaction, modelSpace, data, left, right, scale, created);
                    transaction.Commit();
                }
                _document.Editor.Regen();
            }
            catch
            {
                EraseCreated(created);
                throw;
            }
        }

        private static void EnsureLayer(
            Transaction transaction,
            Database database,
            string name,
            short? colorIndex = null)
        {
            var layers = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
            Color color = colorIndex.HasValue
                ? Color.FromColorIndex(ColorMethod.ByAci, colorIndex.Value)
                : AvailableLayerColor(transaction, layers);
            if (layers.Has(name))
            {
                var existing = (LayerTableRecord)transaction.GetObject(layers[name], OpenMode.ForRead);
                if (!colorIndex.HasValue && existing.Color.ColorIndex == 7)
                {
                    existing.UpgradeOpen();
                    existing.Color = color;
                }
                return;
            }
            layers.UpgradeOpen();
            var layer = new LayerTableRecord { Name = name, Color = color };
            layers.Add(layer);
            transaction.AddNewlyCreatedDBObject(layer, true);
        }

        private static Color AvailableLayerColor(Transaction transaction, LayerTable layers)
        {
            var usedColors = new HashSet<int>();
            foreach (ObjectId id in layers)
            {
                var layer = (LayerTableRecord)transaction.GetObject(id, OpenMode.ForRead);
                if (layer.Name.StartsWith("КР_Ростверки_", StringComparison.OrdinalIgnoreCase) &&
                    layer.Color.ColorIndex != 7)
                    usedColors.Add(ColorKey(layer.Color));
            }

            Color available = FoundationLayers.CapColors.FirstOrDefault(
                color => !usedColors.Contains(ColorKey(color)));
            if (available != null)
                return available;

            for (int index = usedColors.Count; ; index++)
            {
                var color = Color.FromRgb(
                    (byte)(53 + 67 * index),
                    (byte)(97 + 97 * index),
                    (byte)(139 + 137 * index));
                if (usedColors.Add(ColorKey(color)))
                    return color;
            }
        }

        private static int ColorKey(Color color)
        {
            return (color.Red << 16) | (color.Green << 8) | color.Blue;
        }

        private static void SetDynamic(BlockReference block, string propertyName, double value)
        {
            foreach (DynamicBlockReferenceProperty property in block.DynamicBlockReferencePropertyCollection)
            {
                if (property.PropertyName != propertyName)
                    continue;
                property.Value = value;
                return;
            }
            throw new InvalidOperationException($"У блока {block.Name} нет параметра «{propertyName}».");
        }

        private static void GetGeometryBounds(BlockReference block, out double minX, out double maxX)
        {
            var exploded = new DBObjectCollection();
            block.Explode(exploded);
            var xs = new List<double>();
            try
            {
                foreach (Entity entity in exploded)
                {
                    if (!(entity is Polyline))
                        continue;
                    Extents3d bounds = entity.GeometricExtents;
                    xs.Add(bounds.MinPoint.X);
                    xs.Add(bounds.MaxPoint.X);
                }
            }
            finally
            {
                foreach (DBObject entity in exploded)
                    entity.Dispose();
            }
            if (xs.Count == 0)
                throw new InvalidOperationException($"Не удалось прочитать геометрию блока {block.Name}.");
            minX = xs.Min();
            maxX = xs.Max();
        }

        private static void AddAnnotations(
            Transaction transaction,
            BlockTableRecord modelSpace,
            FoundationData data,
            double left,
            double right,
            SectionScale scale,
            ICollection<ObjectId> created)
        {
            double height = Math.Max(scale.UnitsPerMetre * 0.45, 1.0);
            double capTopY = scale.Y(data.CapTop);
            double capBottomY = scale.Y(data.CapBottom);
            double pileTopY = scale.Y(data.PileTop);
            double pileBottomY = scale.Y(data.PileBottom);
            string capLayer = FoundationLayers.CapLayer(data.Name);
            double center = (left + right) / 2.0;

            AddText(transaction, modelSpace, $"{data.Name} {TextValues.FormatLevel(data.CapBottom)}м",
                new Point3d(center, capTopY + 1.4 * height, 0), height, capLayer, created);
            AddLine(transaction, modelSpace, new Point3d(center, capTopY, 0),
                new Point3d(center, capTopY + 1.1 * height, 0), capLayer, created);

            AddLevel(transaction, modelSpace, data.CapTop, capTopY, left, -1, height, capLayer, created);
            AddLevel(transaction, modelSpace, data.CapBottom, capBottomY, left, -1, height, capLayer, created);
            if (data.DrawPiles)
            {
                AddLevel(transaction, modelSpace, data.PileTop, pileTopY, right, 1, height, FoundationLayers.Pile, created);
                AddLevel(transaction, modelSpace, data.PileBottom, pileBottomY, right, 1, height, FoundationLayers.Pile, created);
            }
        }

        private static void AddLevel(
            Transaction transaction,
            BlockTableRecord modelSpace,
            double level,
            double y,
            double x,
            int direction,
            double height,
            string layer,
            ICollection<ObjectId> created)
        {
            double textX = direction < 0 ? x - 4.2 * height : x + 0.8 * height;
            double lineEndX = direction < 0 ? x - 0.8 * height : x + 0.6 * height;
            AddText(transaction, modelSpace, TextValues.FormatLevel(level),
                new Point3d(textX, y + 0.15 * height, 0), height, layer, created);
            AddLine(transaction, modelSpace, new Point3d(x, y, 0), new Point3d(lineEndX, y, 0), layer, created);
        }

        private static void AddText(
            Transaction transaction,
            BlockTableRecord modelSpace,
            string value,
            Point3d position,
            double height,
            string layer,
            ICollection<ObjectId> created)
        {
            var text = new DBText
            {
                TextString = value,
                Position = position,
                Height = height,
                Layer = layer
            };
            modelSpace.AppendEntity(text);
            transaction.AddNewlyCreatedDBObject(text, true);
            created.Add(text.ObjectId);
        }

        private static void AddLine(
            Transaction transaction,
            BlockTableRecord modelSpace,
            Point3d start,
            Point3d end,
            string layer,
            ICollection<ObjectId> created)
        {
            var line = new Line(start, end) { Layer = layer };
            modelSpace.AppendEntity(line);
            transaction.AddNewlyCreatedDBObject(line, true);
            created.Add(line.ObjectId);
        }

        private void EraseCreated(IEnumerable<ObjectId> ids)
        {
            using (Transaction transaction = _document.Database.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in ids.Reverse())
                {
                    if (id.IsNull || id.IsErased || !id.IsValid)
                        continue;
                    var entity = transaction.GetObject(id, OpenMode.ForWrite) as Entity;
                    entity?.Erase();
                }
                transaction.Commit();
            }
        }
    }
}
