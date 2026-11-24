using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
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

        private static FoundationSession _session;

        private static void Execute()
        {
            Document document = AcApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
                return;
            if (_session != null)
            {
                _session.Activate();
                return;
            }
            _session = new FoundationSession(document);
            _session.Start();
        }

        private sealed class FoundationSession
        {
            private readonly Document _document;
            private readonly Editor _editor;
            private List<ScaleMark> _marks;
            private FoundationData _previous;
            private FoundationDialog _dialog;

            internal FoundationSession(Document document)
            {
                _document = document;
                _editor = document.Editor;
            }

            internal void Start()
            {
                try
                {
                    _marks = ScaleReader.Read(_document.Database);
                    ShowDialog();
                }
                catch (System.Exception error)
                {
                    Fail(error);
                }
            }

            internal void Activate()
            {
                if (_dialog != null && !_dialog.IsDisposed)
                    _dialog.Activate();
                else
                    _editor.WriteMessage("\nЗавершите текущее нанесение фундаментов.\n");
            }

            private void ShowDialog()
            {
                _dialog = new FoundationDialog(_previous);
                _dialog.FormClosed += DialogClosed;
                AcApplication.ShowModelessDialog(_dialog);
            }

            private void DialogClosed(object sender, FormClosedEventArgs eventArgs)
            {
                var dialog = (FoundationDialog)sender;
                dialog.FormClosed -= DialogClosed;
                if (ReferenceEquals(_dialog, dialog))
                    _dialog = null;
                try
                {
                    if (dialog.DialogResult != DialogResult.OK)
                    {
                        Finish();
                        return;
                    }

                    FoundationData data = dialog.Data;
                    Apply(data, out string skipped, out int count, out string scaleInfo);
                    _previous = data;
                    _editor.WriteMessage(
                        $"\n{scaleInfo}\n{skipped}Секция {data.Name}: нанесено фундаментов — {count}.\n");

                    DialogResult choice = MessageBox.Show(
                        scaleInfo + "\n" + skipped + $"\nНанесено фундаментов: {count}.\n\n" +
                        "ОК — нанести следующий фундамент по новому списку скважин.\n" +
                        "Отмена — завершить.\n\nDWG не сохраняется автоматически.",
                        "Фундамент нанесён",
                        MessageBoxButtons.OKCancel,
                        MessageBoxIcon.Information,
                        MessageBoxDefaultButton.Button1);
                    if (choice == DialogResult.Cancel)
                    {
                        Finish();
                        return;
                    }
                    ShowDialog();
                }
                catch (System.Exception error)
                {
                    Fail(error);
                }
                finally
                {
                    dialog.Dispose();
                }
            }

            private void Apply(FoundationData data, out string skipped, out int count, out string scaleInfo)
            {
                using (_document.LockDocument())
                {
                    List<SectionScale> scales = BoreholeReader.DetectScales(
                        _document.Database, _marks, data.Boreholes);
                    var details = new List<string>();
                    var allMissing = new List<string>();
                    count = 0;
                    using (TemplateBlocks template = TemplateBlocks.Open(DefaultTemplate))
                    {
                        var drawer = new FoundationDrawer(_document, template);
                        for (int scaleIndex = 0; scaleIndex < scales.Count; scaleIndex++)
                        {
                            SectionScale scale = scales[scaleIndex];
                            List<Borehole> boreholes = BoreholeReader.Select(
                                _document.Database, _marks, scale, data.Boreholes, out List<string> missing);
                            for (int index = 1; index < boreholes.Count; index++)
                                drawer.Draw(data, boreholes[index - 1].X, boreholes[index].X, scale);
                            int created = boreholes.Count - 1;
                            count += created;
                            allMissing.AddRange(missing);
                            details.Add($"Разрез {scaleIndex + 1}: " +
                                        $"{TextValues.FormatLevel(scale.MinimumLevel)}…" +
                                        $"{TextValues.FormatLevel(scale.MaximumLevel)} м, " +
                                        $"{scale.UnitsPerMetre:0.###} единиц/м; фундаментов — {created}.");
                        }
                    }
                    scaleInfo = $"Подходящих разрезов: {scales.Count}.\n" + string.Join("\n", details);
                    List<string> distinctMissing = allMissing.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    skipped = distinctMissing.Count == 0
                        ? string.Empty
                        : $"Не найдены и пропущены скважины: {string.Join(", ", distinctMissing)}.\n";
                }
            }

            private void Fail(System.Exception error)
            {
                _editor.WriteMessage($"\nОшибка KRFOUND: {error}\n");
                MessageBox.Show(
                    error.Message,
                    "Фундаменты на разрезах",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                Finish();
            }

            private void Finish()
            {
                FoundationDialog dialog = _dialog;
                _dialog = null;
                if (dialog != null && !dialog.IsDisposed)
                {
                    dialog.FormClosed -= DialogClosed;
                    dialog.Close();
                    dialog.Dispose();
                }
                if (ReferenceEquals(FoundationCommands._session, this))
                    FoundationCommands._session = null;
            }
        }

    }
}
