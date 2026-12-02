using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Read-only view of a saved prescription (history of the patient).
    ///
    /// The prescription is loaded with all of its medicine lines by
    /// PrescriptionBLL.GetByIdAsync and displayed without any editing.
    /// </summary>
    public sealed class PrescriptionDetailsForm : Form
    {
        private readonly Prescription _prescription;
        private readonly Patient? _patient;
        private readonly Clinic? _clinic;
        private readonly bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblPatient;
        private readonly Label _lblDoctor;
        private readonly Label _lblDate;
        private readonly Label _lblDiagnosisCaption;
        private readonly Label _lblDiagnosis;
        private readonly Label _lblNotesCaption;
        private readonly Label _lblNotes;
        private readonly Label _lblItemsCaption;
        private readonly DataGridView _gridItems;
        private readonly Button _btnClose;
        private readonly Button _btnPrintA5;
        private readonly Button _btnPrintA4;

        private readonly DataGridViewTextBoxColumn _colIndex = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colMedicine = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colDose = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colFrequency = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colDuration = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInstructions = new DataGridViewTextBoxColumn();

        public PrescriptionDetailsForm(Prescription prescription, Patient? patient = null, Clinic? clinic = null)
        {
            _prescription = prescription ?? throw new ArgumentNullException(nameof(prescription));
            _patient = patient;
            _clinic = clinic;

            Text = L.T("prescriptions.detailsTitle", _prescription.PrescriptionID);
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.Background;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(860, 620);
            MinimumSize = new Size(720, 520);

            // ---------------- Header ----------------
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 56,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = Text,
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            // ---------------- Summary ----------------
            var summary = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 104,
                ColumnCount = 2,
                RowCount = 3,
                Padding = new Padding(18, 8, 18, 8),
                BackColor = UiStyle.White
            };
            summary.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130F));
            summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int row = 0; row < 3; row++)
                summary.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));

            _lblPatient = CreateValueLabel();
            _lblDoctor = CreateValueLabel();
            _lblDate = CreateValueLabel();

            summary.Controls.Add(CreateCaption("prescriptions.patient"), 0, 0);
            summary.Controls.Add(_lblPatient, 1, 0);
            summary.Controls.Add(CreateCaption("prescriptions.doctorName"), 0, 1);
            summary.Controls.Add(_lblDoctor, 1, 1);
            summary.Controls.Add(CreateCaption("prescriptions.date"), 0, 2);
            summary.Controls.Add(_lblDate, 1, 2);

            // ---------------- Diagnosis / notes ----------------
            var textPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 150,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(18, 4, 18, 4),
                BackColor = UiStyle.White
            };
            textPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            textPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            textPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));
            textPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            textPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));

            _lblDiagnosisCaption = CreateCaption("prescriptions.diagnosis");
            _lblDiagnosis = CreateReadOnlyBox();
            _lblNotesCaption = CreateCaption("prescriptions.notes");
            _lblNotes = CreateReadOnlyBox();

            textPanel.Controls.Add(_lblDiagnosisCaption, 0, 0);
            textPanel.Controls.Add(_lblDiagnosis, 0, 1);
            textPanel.Controls.Add(_lblNotesCaption, 0, 2);
            textPanel.Controls.Add(_lblNotes, 0, 3);

            // ---------------- Items ----------------
            _lblItemsCaption = CreateCaption("prescriptions.items");
            _lblItemsCaption.Dock = DockStyle.Top;
            _lblItemsCaption.Height = 30;
            _lblItemsCaption.BackColor = UiStyle.White;
            _lblItemsCaption.Padding = new Padding(18, 6, 18, 0);

            _gridItems = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0),
                BackgroundColor = UiStyle.White
            };
            UiStyle.StyleGrid(_gridItems);

            ConfigureColumn(_colIndex, "Index", 6);
            ConfigureColumn(_colMedicine, "MedicineName", 34);
            ConfigureColumn(_colDose, "Dose", 14);
            ConfigureColumn(_colFrequency, "Frequency", 18);
            ConfigureColumn(_colDuration, "Duration", 12);
            ConfigureColumn(_colInstructions, "Instructions", 26);
            UiStyle.CenterGridColumn(_colIndex);
            _gridItems.Columns.AddRange(_colIndex, _colMedicine, _colDose, _colFrequency,
                _colDuration, _colInstructions);
            _gridItems.CellFormatting += OnItemsCellFormatting;

            // ---------------- Footer ----------------
            _btnClose = new RoundedButton { Text = L.T("common.close"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnClose);
            _btnClose.DialogResult = DialogResult.Cancel;

            _btnPrintA5 = new RoundedButton { Text = L.T("prescriptions.printA5"), Width = 130 };
            UiStyle.StyleSecondaryButton(_btnPrintA5);
            _btnPrintA5.Click += (_, _) => Print(false);
            _btnPrintA5.Enabled = _patient != null && _clinic != null;

            _btnPrintA4 = new RoundedButton { Text = L.T("prescriptions.printA4"), Width = 130 };
            UiStyle.StyleSecondaryButton(_btnPrintA4);
            _btnPrintA4.Click += (_, _) => Print(true);
            _btnPrintA4.Enabled = _patient != null && _clinic != null;

            var buttons = UiStyle.CreateDialogButtonBar(_btnPrintA5, _btnPrintA4, _btnClose);

            Controls.Add(_gridItems);
            Controls.Add(_lblItemsCaption);
            Controls.Add(textPanel);
            Controls.Add(summary);
            Controls.Add(buttons);
            Controls.Add(header);

            CancelButton = _btnClose;

            ApplyLanguage();
            BindItems();

            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => OnLanguageChanged(sender, e))); }
                catch (InvalidOperationException) { /* the dialog is closing */ }
                return;
            }

            ApplyLanguage();
            Localization.ApplyRtl(this);
            BindItems();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _languageSubscribed)
                Localization.LanguageChanged -= OnLanguageChanged;

            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------
        //  Data / formatting
        // ------------------------------------------------------------------
        /// <summary>Opens the A5 / A4 preview of this prescription.</summary>
        private void Print(bool a4)
        {
            if (_patient == null || _clinic == null) return;

            try
            {
                if (a4)
                    PrescriptionPrinter.PreviewA4(_prescription, _patient, _clinic, this);
                else
                    PrescriptionPrinter.PreviewA5(_prescription, _patient, _clinic, this);
            }
            catch (Exception ex)
            {
                Logger.Error("Printing prescription " + _prescription.PrescriptionID + " failed.", ex);

                MessageBox.Show(
                    this,
                    L.T("prescriptions.printFailed"),
                    L.T("prescriptions.print"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
        /// <summary>Rows of the items grid (row number + medicine line).</summary>
        private void BindItems()
        {
            var rows = new List<ItemRow>();
            int index = 1;

            foreach (PrescriptionItem item in _prescription.Items)
            {
                rows.Add(new ItemRow
                {
                    Index = index++,
                    MedicineName = item.MedicineName,
                    Dose = item.Dose,
                    Frequency = item.Frequency,
                    Duration = item.Duration,
                    Instructions = item.Instructions
                });
            }

            _gridItems.DataSource = rows;
        }

        private void OnItemsCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _gridItems.Rows.Count) return;
            if (_gridItems.Rows[e.RowIndex].DataBoundItem is not ItemRow) return;

            if (e.ColumnIndex == _colIndex.Index && e.Value is int index)
            {
                e.Value = index.ToString(Localization.FormatCulture);
                e.FormattingApplied = true;
            }
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T("prescriptions.detailsTitle", _prescription.PrescriptionID);
            _lblTitle.Text = Text;

            _lblPatient.Text = _prescription.PatientName ?? string.Empty;
            _lblDoctor.Text = _prescription.DoctorName ?? string.Empty;
            _lblDate.Text = Localization.FormatDateTime(_prescription.CreatedDate);

            _lblDiagnosis.Text = string.IsNullOrWhiteSpace(_prescription.Diagnosis)
                ? L.T("common.none")
                : _prescription.Diagnosis!;

            _lblNotes.Text = string.IsNullOrWhiteSpace(_prescription.Notes)
                ? L.T("common.none")
                : _prescription.Notes!;

            _lblItemsCaption.Text = L.T("prescriptions.items");

            _colIndex.HeaderText = "#";
            _colMedicine.HeaderText = L.T("prescriptions.medicine");
            _colDose.HeaderText = L.T("prescriptions.dose");
            _colFrequency.HeaderText = L.T("prescriptions.frequency");
            _colDuration.HeaderText = L.T("prescriptions.duration");
            _colInstructions.HeaderText = L.T("prescriptions.instructions");

            _btnClose.Text = L.T("common.close");
            _btnPrintA5.Text = L.T("prescriptions.printA5");
            _btnPrintA4.Text = L.T("prescriptions.printA4");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            _lblPatient.TextAlign = alignment;
            _lblDoctor.TextAlign = alignment;
            _lblDate.TextAlign = alignment;
            _lblDiagnosis.TextAlign = alignment;
            _lblNotes.TextAlign = alignment;
            _lblItemsCaption.TextAlign = alignment;

            foreach (Control control in Controls)
            {
                if (control is not TableLayoutPanel panel) continue;

                foreach (Control child in panel.Controls)
                {
                    if (child is Label label && label.Tag is string)
                        label.TextAlign = alignment;
                }
            }
        }

        // ------------------------------------------------------------------
        //  Factories
        // ------------------------------------------------------------------
        private static Label CreateCaption(string localizationKey)
        {
            return new Label
            {
                Text = L.T(localizationKey),
                Tag = localizationKey,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };
        }

        private static Label CreateValueLabel()
        {
            return new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.DefaultFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Margin = new Padding(0),
                Padding = new Padding(0, 0, 6, 0)
            };
        }

        private static Label CreateReadOnlyBox()
        {
            return new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.DefaultFont,
                ForeColor = UiStyle.TextPrimary,
                BackColor = UiStyle.Background,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                AutoEllipsis = true,
                Margin = new Padding(0)
            };
        }

        private static void ConfigureColumn(DataGridViewTextBoxColumn column, string property, int fillWeight)
        {
            column.DataPropertyName = property;
            column.Name = property;
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            column.FillWeight = fillWeight;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            column.ReadOnly = true;
        }

        /// <summary>One row of the read-only items grid.</summary>
        private sealed class ItemRow
        {
            public int Index { get; init; }
            public string MedicineName { get; init; } = string.Empty;
            public string? Dose { get; init; }
            public string? Frequency { get; init; }
            public string? Duration { get; init; }
            public string? Instructions { get; init; }
        }
    }
}
