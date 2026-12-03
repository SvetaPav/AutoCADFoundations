using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;

namespace AutoCADFoundations
{
    internal sealed class Borehole
    {
        public string Name { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public string NormalizedName => BoreholeReader.NormalizeName(Name);
    }

    internal static class BoreholeReader
    {
        private const string DirectBoreholeLayer = "Выработки";

        private static readonly Regex LabelRegex = new Regex(
            @"скв(?:ажина|(?=[\s.,:;0-9-]))\s*[.,:;-]?\s*([A-ZА-Я0-9]+(?:-[A-ZА-Я0-9]+)*)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private sealed class GxrLabel
        {
            public string Value { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
        }

        public static List<SectionScale> DetectScales(
            Database database,
            IReadOnlyCollection<ScaleMark> marks,
            string requestedNames)
        {
            List<string> requested = ParseRequestedNames(requestedNames);
            var candidates = new List<KeyValuePair<SectionScale, List<string>>>();
            foreach (SectionScale scale in ScaleReader.ReadAll(marks))
            {
                List<Borehole> available = Read(database, marks, scale);
                List<string> matches = requested.Where(name => available.Any(borehole =>
                    NamesMatch(borehole.NormalizedName, name))).ToList();
                if (matches.Count > 0)
                    candidates.Add(new KeyValuePair<SectionScale, List<string>>(scale, matches));
            }
            if (candidates.Count == 0)
                throw new InvalidOperationException(
                    "По указанным скважинам не найден разрез. Проверьте номера и подписи скважин.");

            int bestMatches = candidates.Max(candidate => candidate.Value.Count);
            if (bestMatches < 2)
            {
                string message = requested.Count == 2
                    ? $"Не найден общий разрез для скважин {requested[0]} и {requested[1]}. " +
                      "Они должны находиться на одном разрезе."
                    : "Не найден разрез хотя бы с двумя из указанных скважин: " +
                      string.Join(", ", requested) + ".";
                throw new InvalidOperationException(message);
            }

            var selected = candidates.Where(candidate => candidate.Value.Count == bestMatches).ToList();
            var covered = new HashSet<string>(selected.SelectMany(candidate => candidate.Value),
                StringComparer.OrdinalIgnoreCase);
            var selectedCoverage = new HashSet<string>(selected.Select(CoverageKey), StringComparer.Ordinal);
            foreach (var candidate in candidates.Where(candidate =>
                         candidate.Value.Count >= 2 && candidate.Value.Count < bestMatches)
                         .OrderByDescending(candidate => candidate.Value.Count))
            {
                string coverageKey = CoverageKey(candidate);
                if (selectedCoverage.Contains(coverageKey) ||
                    candidate.Value.Any(name => !covered.Contains(name)))
                {
                    selected.Add(candidate);
                    covered.UnionWith(candidate.Value);
                    selectedCoverage.Add(coverageKey);
                }
            }
            return selected.Select(candidate => candidate.Key)
                .OrderByDescending(scale => scale.MinimumY)
                .ThenBy(scale => scale.X)
                .ToList();
        }

        private static string CoverageKey(KeyValuePair<SectionScale, List<string>> candidate)
        {
            return string.Join("\n", candidate.Value.OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
        }

        public static List<string> MissingOnAllScales(IReadOnlyList<List<string>> missingByScale)
        {
            if (missingByScale.Count == 0)
                return new List<string>();
            return missingByScale[0]
                .Where(name => missingByScale.All(missing =>
                    missing.Contains(name, StringComparer.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static List<Borehole> Select(
            Database database,
            IReadOnlyCollection<ScaleMark> marks,
            SectionScale scale,
            string requestedNames,
            out List<string> missingNames)
        {
            List<Borehole> available = Read(database, marks, scale);
            if (available.Count == 0)
                throw new InvalidOperationException(
                    "В выбранном разрезе не найдены подписи скважин. " +
                    "Поддерживаются MText «Скв,…» и номера в блоках GXR_400.");

            List<string> requested = ParseRequestedNames(requestedNames);

            var selected = new List<Borehole>();
            missingNames = new List<string>();
            foreach (string name in requested)
            {
                List<Borehole> matches = available.Where(borehole =>
                    NamesMatch(borehole.NormalizedName, name)).ToList();
                if (matches.Count == 0)
                {
                    missingNames.Add(name);
                    continue;
                }
                if (matches.Count > 1)
                    throw new InvalidOperationException(
                        $"Скважина «{name}» встречается в выбранном разрезе несколько раз. Уточните разрез.");
                selected.Add(matches[0]);
            }

            if (selected.Count < 2)
            {
                string names = string.Join(", ", available.OrderBy(borehole => borehole.X)
                    .Select(borehole => borehole.Name));
                string missing = string.Join(", ", missingNames);
                throw new InvalidOperationException(
                    "После пропуска отсутствующих скважин осталось меньше двух — нанесение невозможно. " +
                    $"Не найдены: {missing}. Доступны: {names}.");
            }

            selected = selected.OrderBy(borehole => borehole.X).ToList();
            for (int index = 1; index < selected.Count; index++)
            {
                if (Math.Abs(selected[index].X - selected[index - 1].X) < 1e-9)
                    throw new InvalidOperationException("У выбранных скважин совпадают координаты осей.");
            }
            return selected;
        }

        public static List<Borehole> Read(
            Database database,
            IReadOnlyCollection<ScaleMark> marks,
            SectionScale scale)
        {
            double verticalMargin = Math.Max(
                (scale.MaximumY - scale.MinimumY) * 0.1,
                scale.UnitsPerMetre * 2.0);
            double minimumY = scale.MinimumY - verticalMargin;
            double maximumY = scale.MaximumY + verticalMargin;
            double directMinimumY = scale.MinimumY - Math.Max(
                verticalMargin, scale.UnitsPerMetre * 3.0);
            double nextScaleX = marks
                .Where(mark => mark.X > scale.X + 1.0 && mark.Y >= minimumY && mark.Y <= maximumY)
                .Select(mark => mark.X)
                .OrderBy(x => x)
                .DefaultIfEmpty(double.PositiveInfinity)
                .First();

            var boreholes = new List<Borehole>();
            var gxrLabels = new List<GxrLabel>();
            var gxrAxes = new List<double>();
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                var blockTable = (BlockTable)transaction.GetObject(database.BlockTableId, OpenMode.ForRead);
                var modelSpace = (BlockTableRecord)transaction.GetObject(
                    blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in modelSpace)
                {
                    DBObject item = transaction.GetObject(id, OpenMode.ForRead);
                    if (item is MText mtext)
                    {
                        if (mtext.Layer == DirectBoreholeLayer)
                            AddDirectLabel(boreholes, mtext.Text, mtext.Location.X, mtext.Location.Y,
                                scale.X, nextScaleX, directMinimumY, maximumY);
                        else
                            AddLabel(boreholes, mtext.Text, mtext.Location.X, mtext.Location.Y,
                                scale.X, nextScaleX, minimumY, maximumY);
                        continue;
                    }
                    if (item is DBText dbText)
                    {
                        if (dbText.Layer == DirectBoreholeLayer)
                            AddDirectLabel(boreholes, dbText.TextString, dbText.Position.X, dbText.Position.Y,
                                scale.X, nextScaleX, directMinimumY, maximumY);
                        else
                            AddLabel(boreholes, dbText.TextString, dbText.Position.X, dbText.Position.Y,
                                scale.X, nextScaleX, minimumY, maximumY);
                        continue;
                    }
                    if (!(item is BlockReference block))
                        continue;
                    string blockName = BlockReferenceNames.Effective(transaction, block);
                    if (blockName == "GXR_410")
                    {
                        if (block.Position.X > scale.X + 1.0 && block.Position.X < nextScaleX - 1.0 &&
                            block.Position.Y >= minimumY && block.Position.Y <= maximumY)
                            gxrAxes.Add(block.Position.X);
                        continue;
                    }
                    if (blockName != "GXR_400")
                        continue;

                    foreach (ObjectId attributeId in block.AttributeCollection)
                    {
                        if (!(transaction.GetObject(attributeId, OpenMode.ForRead) is AttributeReference attribute))
                            continue;
                        double axisX = block.Position.X - 2.0 * block.ScaleFactors.X;
                        if (axisX <= scale.X + 1.0 || axisX >= nextScaleX - 1.0 ||
                            block.Position.Y < minimumY || block.Position.Y > maximumY)
                            break;
                        gxrLabels.Add(new GxrLabel
                        {
                            Value = attribute.TextString,
                            X = axisX,
                            Y = block.Position.Y
                        });
                        break;
                    }
                }
                transaction.Commit();
            }

            foreach (var group in gxrLabels
                .Select(label => new
                {
                    Label = label,
                    Axis = gxrAxes.OrderBy(axis => Math.Abs(axis - label.X)).FirstOrDefault()
                })
                .Where(item => gxrAxes.Count > 0 && Math.Abs(item.Axis - item.Label.X) <= 0.5)
                .GroupBy(item => Math.Round(item.Axis, 3)))
            {
                GxrLabel label = group.OrderByDescending(item => item.Label.Y).First().Label;
                string name = NormalizeName(label.Value);
                if (name.Length == 0 || label.X <= scale.X + 1.0 || label.X >= nextScaleX - 1.0 ||
                    label.Y < minimumY || label.Y > maximumY)
                    continue;
                boreholes.Add(new Borehole { Name = name, X = label.X, Y = label.Y });
            }

            return boreholes
                .GroupBy(borehole => borehole.NormalizedName + "|" + Math.Round(borehole.X, 3),
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderByDescending(borehole => borehole.Y).First())
                .OrderBy(borehole => borehole.X)
                .ToList();
        }

        private static List<string> ParseRequestedNames(string requestedNames)
        {
            List<string> requested = Regex.Split(requestedNames ?? string.Empty, @"[,;\r\n]+")
                .Select(value => NormalizeName(value))
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (requested.Count < 2)
                throw new InvalidOperationException(
                    "Введите не меньше двух разных скважин через запятую. " +
                    "Ростверк строится между каждой соседней парой.");
            return requested;
        }

        public static string NormalizeName(string value)
        {
            string name = (value ?? string.Empty).Trim();
            Match match = LabelRegex.Match(name);
            if (match.Success)
                name = match.Groups[1].Value;
            else
                name = Regex.Replace(name, @"^скв(?:ажина)?\s*[.,:;-]?\s*",
                    string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return Regex.Replace(name, @"\s+", string.Empty).ToUpperInvariant();
        }

        private static void AddDirectLabel(
            ICollection<Borehole> boreholes,
            string contents,
            double x,
            double y,
            double scaleX,
            double nextScaleX,
            double minimumY,
            double maximumY)
        {
            string name = NormalizeName(contents);
            if (!name.Any(char.IsDigit) ||
                !Regex.IsMatch(name, @"^[A-ZА-Я0-9]+(?:-[A-ZА-Я0-9]+)*$") ||
                x <= scaleX + 1.0 || x >= nextScaleX - 1.0 || y < minimumY || y > maximumY)
                return;
            boreholes.Add(new Borehole { Name = name, X = x, Y = y });
        }

        private static void AddLabel(
            ICollection<Borehole> boreholes,
            string contents,
            double x,
            double y,
            double scaleX,
            double nextScaleX,
            double minimumY,
            double maximumY)
        {
            Match match = LabelRegex.Match(contents ?? string.Empty);
            if (!match.Success || x <= scaleX + 1.0 || x >= nextScaleX - 1.0 ||
                y < minimumY || y > maximumY)
                return;
            boreholes.Add(new Borehole { Name = match.Groups[1].Value, X = x, Y = y });
        }

        private static bool NamesMatch(string available, string requested)
        {
            if (available.Equals(requested, StringComparison.OrdinalIgnoreCase))
                return true;
            return ShortName(available).Equals(requested, StringComparison.OrdinalIgnoreCase);
        }

        private static string ShortName(string name)
        {
            int separator = name.LastIndexOf('-');
            return separator >= 0 && separator + 1 < name.Length ? name.Substring(separator + 1) : name;
        }
    }
}
