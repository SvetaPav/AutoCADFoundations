using System;
using System.Collections.Generic;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Application;

namespace AutoCADFoundations
{
    public sealed class PluginEntry : IExtensionApplication
    {
        public void Initialize()
        {
            Document document = AcApplication.DocumentManager.MdiActiveDocument;
            document?.Editor.WriteMessage("\nФундаменты на разрезах: команда KRFOUND или ФУНДАМЕНТЫ.\n");
        }

        public void Terminate()
        {
        }
    }

    public sealed class FoundationCommands
    {
        private const string DefaultTemplate =
            @"\\synology\Отдел_ЦГЭ\01 - Тюмень\ДОК_Коммунистическая\ГП-4\02_ГО_Геотехнический отчет\Определение параметров\ДОК_ГП-4к_Фундаменты на разрезах ГО.dwg";

        [CommandMethod("KRFOUND")]
        public void RunFoundations()
        {
            Execute();
        }

        [CommandMethod("ФУНДАМЕНТЫ")]
        public void RunFoundationsRussian()
        {
            Execute();
        }

        private static void Execute()
        {
            Document document = AcApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
                return;
            Editor editor = document.Editor;
            try
            {
                using (document.LockDocument())
                using (TemplateBlocks template = TemplateBlocks.Open(DefaultTemplate))
                {
                    List<ScaleMark> marks = ScaleReader.Read(document.Database);
                    SectionScale scale = SelectScale(editor, marks);
                    if (scale == null)
                        return;

                    var drawer = new FoundationDrawer(document, template);
                    FoundationData previous = null;
                    while (true)
                    {
                        FoundationData data;
                        using (var dialog = new FoundationDialog(previous))
                        {
                            if (AcApplication.ShowModalDialog(dialog) != DialogResult.OK)
                                return;
                            data = dialog.Data;
                        }

                        List<Borehole> boreholes = BoreholeReader.Select(
                            document.Database, marks, scale, data.Boreholes, out List<string> missing);
                        for (int index = 1; index < boreholes.Count; index++)
                        {
                            drawer.Draw(data, boreholes[index - 1].X, boreholes[index].X, scale);
                        }
                        previous = data;
                        string skipped = missing.Count == 0
                            ? string.Empty
                            : $"Не найдены и пропущены скважины: {string.Join(", ", missing)}.\n";
                        editor.WriteMessage(
                            $"\n{skipped}Секция {data.Name}: нанесено фундаментов — {boreholes.Count - 1}.\n");

                        DialogResult choice = MessageBox.Show(
                            skipped + $"\nНанесено фундаментов: {boreholes.Count - 1}.\n\n" +
                            "Да — следующий фундамент в этом разрезе.\n" +
                            "Нет — выбрать высотную шкалу другого разреза.\n" +
                            "Отмена — завершить.\n\nDWG не сохраняется автоматически.",
                            "Фундамент нанесён",
                            MessageBoxButtons.YesNoCancel,
                            MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button1);
                        if (choice == DialogResult.Cancel)
                            return;
                        if (choice == DialogResult.No)
                        {
                            scale = SelectScale(editor, marks);
                            if (scale == null)
                                return;
                        }
                    }
                }
            }
            catch (System.Exception error)
            {
                editor.WriteMessage($"\nОшибка KRFOUND: {error}\n");
                MessageBox.Show(
                    error.Message,
                    "Фундаменты на разрезах",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private static SectionScale SelectScale(Editor editor, IReadOnlyCollection<ScaleMark> marks)
        {
            Point3d? point = GetPoint(editor, "\nУкажите высотную шкалу слева от разреза: ", null);
            if (!point.HasValue)
                return null;
            SectionScale scale = ScaleReader.FromPoint(marks, point.Value);
            MessageBox.Show(
                $"Прочитано отметок: {scale.MarksCount}\n" +
                $"Диапазон: {TextValues.FormatLevel(scale.MinimumLevel)}…{TextValues.FormatLevel(scale.MaximumLevel)} м\n" +
                $"Вертикальный масштаб: {scale.UnitsPerMetre:0.###} единиц чертежа на 1 м\n" +
                $"Максимальное расхождение: {scale.MaxError:0.###} единиц чертежа",
                "Высотная шкала разреза",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return scale;
        }

        private static Point3d? GetPoint(Editor editor, string prompt, Point3d? basePoint)
        {
            var options = new PromptPointOptions(prompt);
            if (basePoint.HasValue)
            {
                options.BasePoint = basePoint.Value;
                options.UseBasePoint = true;
            }
            PromptPointResult result = editor.GetPoint(options);
            return result.Status == PromptStatus.OK ? result.Value : (Point3d?)null;
        }
    }
}
