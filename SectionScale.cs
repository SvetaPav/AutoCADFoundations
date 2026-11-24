using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace AutoCADFoundations
{
    internal static class TextValues
    {
        public static bool TryParseLevel(string value, out double result)
        {
            string normalized = (value ?? string.Empty).Trim().Replace(',', '.');
            return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
        }

        public static double ParseLevel(string value)
        {
            if (!TryParseLevel(value, out double result))
                throw new InvalidOperationException($"Некорректное число: {value}");
            return result;
        }

        public static string FormatLevel(double value)
        {
            return value.ToString("0.000", CultureInfo.InvariantCulture).Replace('.', ',');
        }
    }

    internal sealed class ScaleMark
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Level { get; set; }
        public ObjectId Id { get; set; }
    }

    internal sealed class SectionScale
    {
        public double OriginY { get; private set; }
        public double OriginLevel { get; private set; }
        public double UnitsPerMetre { get; private set; }
        public double X { get; private set; }
        public double MinimumY { get; private set; }
        public double MaximumY { get; private set; }
        public double MinimumLevel { get; private set; }
        public double MaximumLevel { get; private set; }
        public double MaxError { get; private set; }
        public int MarksCount { get; private set; }

        public double Y(double level)
        {
            return OriginY + (level - OriginLevel) * UnitsPerMetre;
        }

        public double Height(double upperLevel, double lowerLevel)
        {
            return (upperLevel - lowerLevel) * UnitsPerMetre;
        }

        public static SectionScale FromMarks(IReadOnlyCollection<ScaleMark> marks)
        {
            if (marks.Count < 2)
                throw new InvalidOperationException("В выбранной высотной шкале найдено меньше двух числовых отметок.");

            double meanY = marks.Average(mark => mark.Y);
            double meanLevel = marks.Average(mark => mark.Level);
            double denominator = marks.Sum(mark => Math.Pow(mark.Level - meanLevel, 2));
            if (Math.Abs(denominator) < 1e-12)
                throw new InvalidOperationException("Все прочитанные отметки шкалы одинаковы.");

            double unitsPerMetre = marks.Sum(mark =>
                (mark.Level - meanLevel) * (mark.Y - meanY)) / denominator;
            if (unitsPerMetre <= 0)
                throw new InvalidOperationException("Отметки высотной шкалы должны увеличиваться вместе с координатой Y.");

            double maxError = marks.Max(mark =>
                Math.Abs(mark.Y - (meanY + (mark.Level - meanLevel) * unitsPerMetre)));
            if (maxError > unitsPerMetre * 0.05)
                throw new InvalidOperationException("Отметки не образуют линейную высотную шкалу. Укажите шкалу другого разреза.");

            return new SectionScale
            {
                OriginY = meanY,
                OriginLevel = meanLevel,
                UnitsPerMetre = unitsPerMetre,
                X = marks.Average(mark => mark.X),
                MinimumY = marks.Min(mark => mark.Y),
                MaximumY = marks.Max(mark => mark.Y),
                MinimumLevel = marks.Min(mark => mark.Level),
                MaximumLevel = marks.Max(mark => mark.Level),
                MaxError = maxError,
                MarksCount = marks.Count
            };
        }
    }

    internal static class ScaleReader
    {
        private const string GxrLayer = "GXR_ОФОРМЛЕНИЕ_РАЗРЕЗА";
        private const string TextScaleLayer = "Абсолютная отметка";
        private const string DirectTextScaleLayer = "Масштабная линейка";
        private static readonly HashSet<string> GxrBlocks = new HashSet<string> { "GXR_406", "GXR_408" };
        private static readonly HashSet<string> TickBlocks = new HashSet<string> { "11", "22" };

        private sealed class TextCandidate
        {
            public Point3d Position { get; set; }
            public double Height { get; set; }
            public string Contents { get; set; }
            public ObjectId Id { get; set; }
        }

        public static List<ScaleMark> Read(Database database)
        {
            var marks = new List<ScaleMark>();
            var ticks = new List<Point3d>();
            var texts = new List<TextCandidate>();

            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                var blockTable = (BlockTable)transaction.GetObject(database.BlockTableId, OpenMode.ForRead);
                var modelSpace = (BlockTableRecord)transaction.GetObject(
                    blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in modelSpace)
                {
                    DBObject item = transaction.GetObject(id, OpenMode.ForRead);
                    var blockReference = item as BlockReference;
                    if (blockReference != null)
                    {
                        string effectiveName = BlockReferenceNames.Effective(transaction, blockReference);
                        if (blockReference.Layer == TextScaleLayer && TickBlocks.Contains(effectiveName))
                            ticks.Add(blockReference.Position);

                        if (blockReference.Layer != GxrLayer || !GxrBlocks.Contains(effectiveName))
                            continue;

                        foreach (ObjectId attributeId in blockReference.AttributeCollection)
                        {
                            var attribute = transaction.GetObject(attributeId, OpenMode.ForRead) as AttributeReference;
                            if (attribute == null || attribute.Tag != "0,0" ||
                                !TextValues.TryParseLevel(attribute.TextString, out double level))
                                continue;

                            marks.Add(new ScaleMark
                            {
                                X = blockReference.Position.X,
                                Y = blockReference.Position.Y,
                                Level = level,
                                Id = blockReference.ObjectId
                            });
                            break;
                        }
                        continue;
                    }

                    if (item is MText text)
                    {
                        if (text.Layer == DirectTextScaleLayer)
                        {
                            if (TextValues.TryParseLevel(text.Text, out double level))
                            {
                                marks.Add(new ScaleMark
                                {
                                    X = text.Location.X,
                                    Y = text.Location.Y,
                                    Level = level,
                                    Id = text.ObjectId
                                });
                            }
                        }
                        else if (text.Layer == TextScaleLayer)
                        {
                            texts.Add(new TextCandidate
                            {
                                Position = text.Location,
                                Height = text.TextHeight,
                                Contents = text.Text,
                                Id = text.ObjectId
                            });
                        }
                    }
                }
                transaction.Commit();
            }

            foreach (TextCandidate text in texts)
            {
                if (!TextValues.TryParseLevel(text.Contents, out double level))
                    continue;

                double xTolerance = Math.Max(250.0, text.Height * 10.0);
                double yTolerance = Math.Max(20.0, text.Height * 0.5);
                var candidates = ticks.Where(tick =>
                    Math.Abs(tick.X - text.Position.X) <= xTolerance &&
                    Math.Abs(tick.Y - text.Position.Y) <= yTolerance).ToList();
                if (candidates.Count == 0)
                    continue;

                Point3d nearestTick = candidates.OrderBy(tick =>
                    Math.Pow(tick.X - text.Position.X, 2) + Math.Pow(tick.Y - text.Position.Y, 2)).First();
                marks.Add(new ScaleMark
                {
                    X = nearestTick.X,
                    Y = nearestTick.Y,
                    Level = level,
                    Id = text.Id
                });
            }
            return marks;
        }

        public static List<SectionScale> ReadAll(IReadOnlyCollection<ScaleMark> marks)
        {
            if (marks.Count == 0)
                throw new InvalidOperationException(
                    "В чертеже не найдена поддерживаемая высотная шкала. Нужны блоки GXR_406/GXR_408, " +
                    "числовые подписи на слое «Абсолютная отметка» с блоками 11/22 " +
                    "либо подписи на слое «Масштабная линейка».");

            var scales = new List<SectionScale>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (ScaleMark mark in marks)
            {
                SectionScale scale;
                try
                {
                    scale = FromPoint(marks, new Point3d(mark.X, mark.Y, 0));
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                string key = $"{scale.X:0.###}|{scale.MinimumY:0.###}|" +
                             $"{scale.MaximumY:0.###}|{scale.MarksCount}";
                if (keys.Add(key))
                    scales.Add(scale);
            }
            if (scales.Count == 0)
                throw new InvalidOperationException("Не удалось собрать высотные шкалы из найденных отметок.");
            return scales;
        }

        public static SectionScale FromPoint(IReadOnlyCollection<ScaleMark> marks, Point3d pickedPoint)
        {
            if (marks.Count == 0)
                throw new InvalidOperationException(
                    "В чертеже не найдена поддерживаемая высотная шкала. Нужны блоки GXR_406/GXR_408, " +
                    "числовые подписи на слое «Абсолютная отметка» с блоками 11/22 " +
                    "либо подписи на слое «Масштабная линейка».");

            ScaleMark nearest = marks.OrderBy(mark =>
                Math.Pow(mark.X - pickedPoint.X, 2) + Math.Pow(mark.Y - pickedPoint.Y, 2)).First();
            var column = marks.Where(mark => Math.Abs(mark.X - nearest.X) <= 1.0)
                .OrderByDescending(mark => mark.Y).ToList();
            int center = column.FindIndex(mark => mark.Id.Equals(nearest.Id));
            var steps = column.Where(mark => Math.Abs(mark.Y - nearest.Y) > 1e-9)
                .Select(mark => Math.Abs(mark.Y - nearest.Y)).ToList();
            if (steps.Count == 0)
                throw new InvalidOperationException("Рядом с указанной точкой найдена только одна отметка высотной шкалы.");

            double maximumGap = steps.Min() * 2.5 + 1e-6;
            int first = center;
            while (first > 0 && column[first - 1].Y - column[first].Y <= maximumGap)
                first--;
            int last = center;
            while (last + 1 < column.Count && column[last].Y - column[last + 1].Y <= maximumGap)
                last++;
            return SectionScale.FromMarks(column.Skip(first).Take(last - first + 1).ToList());
        }
    }
}
