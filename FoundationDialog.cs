using System;
using System.Globalization;
using System.Windows.Forms;

namespace AutoCADFoundations
{
    internal sealed class FoundationData
    {
        public string Name { get; set; } = "С1";
        public double CapBottom { get; set; } = 100.0;
        public double CapThickness { get; set; } = 1.2;
        public double PreparationThickness { get; set; } = 0.2;
        public double CapTop => CapBottom + CapThickness;
        public bool DrawPiles { get; set; } = true;
        public double PileTop { get; set; }
        public double PileBottom { get; set; }
        public bool PileTopAutomatic { get; set; } = true;
        public bool PileBottomAutomatic { get; set; } = true;
        public double PileSize { get; set; } = 300.0;
        public string Boreholes { get; set; } = string.Empty;

        public FoundationData()
        {
            PileTop = CapBottom + 0.5;
            PileBottom = PileTop - 10.0;
        }

        public string TemplateKind
        {
            get
            {
                if (Name.StartsWith("С2", StringComparison.OrdinalIgnoreCase))
                    return "С2";
                if (Name.StartsWith("ДОО", StringComparison.OrdinalIgnoreCase))
                    return "ДОО";
                return "С1";
            }
        }

        public FoundationData Clone()
        {
            return (FoundationData)MemberwiseClone();
        }

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Name))
                throw new InvalidOperationException("Введите название секции.");
            if (CapThickness <= 0)
                throw new InvalidOperationException("Толщина ростверка должна быть положительной.");
            if (PreparationThickness <= 0)
                throw new InvalidOperationException("Толщина подготовки должна быть положительной.");
            if (DrawPiles && PileTop <= PileBottom)
                throw new InvalidOperationException("Верх свай должен быть выше их низа.");
            if (DrawPiles && PileSize <= 0)
                throw new InvalidOperationException("Размер сваи должен быть положительным.");
            if (string.IsNullOrWhiteSpace(Boreholes))
                throw new InvalidOperationException("Введите скважины через запятую.");
        }
    }

    internal sealed class FoundationDialog : Form
    {
        private readonly TextBox _name = new TextBox();
        private readonly TextBox _capBottom = new TextBox();
        private readonly TextBox _capThickness = new TextBox();
        private readonly TextBox _preparationThickness = new TextBox();
        private readonly CheckBox _drawPiles = new CheckBox { AutoSize = true };
        private readonly TextBox _pileTop = new TextBox();
        private readonly TextBox _pileBottom = new TextBox();
        private readonly TextBox _pileSize = new TextBox();
        private readonly TextBox _boreholes = new TextBox();
        private bool _pileTopEdited;
        private bool _pileBottomEdited;
        private bool _updatingPileLevels;

        public FoundationData Data { get; private set; }

        public FoundationDialog(FoundationData previous)
        {
            FoundationData data = previous?.Clone() ?? new FoundationData();
            _pileTopEdited = !data.PileTopAutomatic;
            _pileBottomEdited = !data.PileBottomAutomatic;
            Text = "Фундаменты на инженерно-геологическом разрезе";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new System.Drawing.Size(500, 436);

            _name.Text = data.Name;
            _capBottom.Text = TextValues.FormatLevel(data.CapBottom);
            _capThickness.Text = data.CapThickness.ToString("0.###", CultureInfo.InvariantCulture);
            _preparationThickness.Text = data.PreparationThickness.ToString("0.###", CultureInfo.InvariantCulture);
            _drawPiles.Text = "Наносить сваи";
            _drawPiles.Checked = data.DrawPiles;
            _pileTop.Text = TextValues.FormatLevel(data.PileTop);
            _pileBottom.Text = TextValues.FormatLevel(data.PileBottom);
            _pileSize.Text = data.PileSize.ToString("0.###", CultureInfo.InvariantCulture);
            _boreholes.Text = data.Boreholes;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 2,
                RowCount = 11
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 290));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int row = 0; row < 9; row++)
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));

            AddRow(layout, 0, "Название секции", _name);
            AddRow(layout, 1, "Низ ростверка, м", _capBottom);
            AddRow(layout, 2, "Толщина ростверка, м", _capThickness);
            AddRow(layout, 3, "Толщина подготовки, м", _preparationThickness);
            layout.Controls.Add(_drawPiles, 0, 4);
            layout.SetColumnSpan(_drawPiles, 2);
            AddRow(layout, 5, "Верх свай, м", _pileTop);
            AddRow(layout, 6, "Низ свай, м", _pileBottom);
            AddRow(layout, 7, "Размер сваи (ширина/диаметр), мм", _pileSize);
            AddRow(layout, 8, "Скважины через запятую", _boreholes);

            var hint = new Label
            {
                Text = "Пример: 6, 4, 21, 1 или ТСЗ-6, ТСЗ-4, ТСЗ-21.\r\n" +
                       "Ростверки строятся между соседними скважинами слева направо.",
                AutoSize = false,
                Dock = DockStyle.Fill,
                ForeColor = System.Drawing.Color.DimGray
            };
            layout.Controls.Add(hint, 0, 9);
            layout.SetColumnSpan(hint, 2);

            var okButton = new Button { Text = "Нанести", DialogResult = DialogResult.None, Width = 100 };
            var cancelButton = new Button { Text = "Завершить", DialogResult = DialogResult.Cancel, Width = 100 };
            okButton.Click += Accept;
            cancelButton.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Fill
            };
            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(okButton);
            layout.Controls.Add(buttons, 0, 10);
            layout.SetColumnSpan(buttons, 2);
            Controls.Add(layout);
            AcceptButton = okButton;
            CancelButton = cancelButton;
            _capBottom.TextChanged += delegate { UpdatePileLevels(); };
            _pileTop.TextChanged += delegate
            {
                if (!_updatingPileLevels)
                    _pileTopEdited = true;
            };
            _pileBottom.TextChanged += delegate
            {
                if (!_updatingPileLevels)
                    _pileBottomEdited = true;
            };
            _drawPiles.CheckedChanged += delegate { UpdatePileFields(); };
            UpdatePileFields();
            Shown += delegate { _capBottom.Focus(); _capBottom.SelectAll(); };
        }

        private void UpdatePileLevels()
        {
            if (!TextValues.TryParseLevel(_capBottom.Text, out double capBottom))
                return;
            double pileTop;
            if (_pileTopEdited)
            {
                if (!TextValues.TryParseLevel(_pileTop.Text, out pileTop))
                    return;
            }
            else
            {
                pileTop = capBottom + 0.5;
            }

            _updatingPileLevels = true;
            try
            {
                if (!_pileTopEdited)
                    _pileTop.Text = TextValues.FormatLevel(pileTop);
                if (!_pileBottomEdited)
                    _pileBottom.Text = TextValues.FormatLevel(pileTop - 10.0);
            }
            finally
            {
                _updatingPileLevels = false;
            }
        }

        private void UpdatePileFields()
        {
            _pileTop.Enabled = _drawPiles.Checked;
            _pileBottom.Enabled = _drawPiles.Checked;
            _pileSize.Enabled = _drawPiles.Checked;
        }

        private static void AddRow(TableLayoutPanel layout, int row, string labelText, Control control)
        {
            var label = new Label
            {
                Text = labelText,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft
            };
            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(3, 4, 3, 4);
            layout.Controls.Add(label, 0, row);
            layout.Controls.Add(control, 1, row);
        }

        private void Accept(object sender, EventArgs eventArgs)
        {
            try
            {
                var data = new FoundationData
                {
                    Name = _name.Text.Trim(),
                    CapBottom = TextValues.ParseLevel(_capBottom.Text),
                    CapThickness = TextValues.ParseLevel(_capThickness.Text),
                    PreparationThickness = TextValues.ParseLevel(_preparationThickness.Text),
                    DrawPiles = _drawPiles.Checked,
                    PileTopAutomatic = !_pileTopEdited,
                    PileBottomAutomatic = !_pileBottomEdited,
                    Boreholes = _boreholes.Text.Trim()
                };
                if (data.DrawPiles)
                {
                    data.PileTop = TextValues.ParseLevel(_pileTop.Text);
                    data.PileBottom = TextValues.ParseLevel(_pileBottom.Text);
                    data.PileSize = TextValues.ParseLevel(_pileSize.Text);
                }
                data.Validate();
                Data = data;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception error) when (error is InvalidOperationException || error is FormatException)
            {
                MessageBox.Show(this, error.Message, "Проверьте данные", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
