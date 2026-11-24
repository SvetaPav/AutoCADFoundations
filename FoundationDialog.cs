using System;
using System.Globalization;
using System.Windows.Forms;

namespace AutoCADFoundations
{
    internal sealed class FoundationData
    {
        public string Kind { get; set; } = "С1";
        public string Name { get; set; } = "С1";
        public double CapTop { get; set; }
        public double CapBottom { get; set; } = -1.2;
        public double PileTop { get; set; } = 0.5;
        public double PileBottom { get; set; } = -9.5;
        public double PileSize { get; set; } = 300.0;

        public FoundationData Clone()
        {
            return (FoundationData)MemberwiseClone();
        }

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Name))
                throw new InvalidOperationException("Введите обозначение фундамента.");
            if (CapTop <= CapBottom)
                throw new InvalidOperationException("Верх ростверка должен быть выше его низа.");
            if (PileTop <= PileBottom)
                throw new InvalidOperationException("Верх свай должен быть выше их низа.");
            if (PileSize <= 0)
                throw new InvalidOperationException("Размер сваи должен быть положительным.");
        }
    }

    internal sealed class FoundationDialog : Form
    {
        private readonly ComboBox _kind = new ComboBox();
        private readonly TextBox _name = new TextBox();
        private readonly TextBox _capTop = new TextBox();
        private readonly TextBox _capBottom = new TextBox();
        private readonly TextBox _pileTop = new TextBox();
        private readonly TextBox _pileBottom = new TextBox();
        private readonly TextBox _pileSize = new TextBox();

        public FoundationData Data { get; private set; }

        public FoundationDialog(FoundationData previous)
        {
            FoundationData data = previous?.Clone() ?? new FoundationData();
            Text = "Фундамент на инженерно-геологическом разрезе";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new System.Drawing.Size(470, 370);

            _kind.DropDownStyle = ComboBoxStyle.DropDownList;
            _kind.Items.AddRange(new object[] { "С1", "С2", "ДОО" });
            _kind.SelectedItem = data.Kind;
            _kind.SelectedIndexChanged += delegate { _name.Text = _kind.Text; };
            _name.Text = data.Name;
            _capTop.Text = TextValues.FormatLevel(data.CapTop);
            _capBottom.Text = TextValues.FormatLevel(data.CapBottom);
            _pileTop.Text = TextValues.FormatLevel(data.PileTop);
            _pileBottom.Text = TextValues.FormatLevel(data.PileBottom);
            _pileSize.Text = data.PileSize.ToString("0.###", CultureInfo.InvariantCulture);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 2,
                RowCount = 9
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            AddRow(layout, 0, "Тип / слой", _kind);
            AddRow(layout, 1, "Обозначение", _name);
            AddRow(layout, 2, "Верх ростверка, м", _capTop);
            AddRow(layout, 3, "Низ ростверка, м", _capBottom);
            AddRow(layout, 4, "Верх свай, м", _pileTop);
            AddRow(layout, 5, "Низ свай, м", _pileBottom);
            AddRow(layout, 6, "Размер сваи (ширина/диаметр), мм", _pileSize);

            var hint = new Label
            {
                Text = "После «Нанести» укажите в AutoCAD левую и правую границы ростверка.",
                AutoSize = false,
                Dock = DockStyle.Fill,
                ForeColor = System.Drawing.Color.DimGray
            };
            layout.Controls.Add(hint, 0, 7);
            layout.SetColumnSpan(hint, 2);

            var okButton = new Button { Text = "Нанести", DialogResult = DialogResult.None, Width = 100 };
            var cancelButton = new Button { Text = "Завершить", DialogResult = DialogResult.Cancel, Width = 100 };
            okButton.Click += Accept;
            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Fill
            };
            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(okButton);
            layout.Controls.Add(buttons, 0, 8);
            layout.SetColumnSpan(buttons, 2);
            Controls.Add(layout);
            AcceptButton = okButton;
            CancelButton = cancelButton;
            Shown += delegate { _capTop.Focus(); _capTop.SelectAll(); };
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
                    Kind = _kind.Text,
                    Name = _name.Text.Trim(),
                    CapTop = TextValues.ParseLevel(_capTop.Text),
                    CapBottom = TextValues.ParseLevel(_capBottom.Text),
                    PileTop = TextValues.ParseLevel(_pileTop.Text),
                    PileBottom = TextValues.ParseLevel(_pileBottom.Text),
                    PileSize = TextValues.ParseLevel(_pileSize.Text)
                };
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
