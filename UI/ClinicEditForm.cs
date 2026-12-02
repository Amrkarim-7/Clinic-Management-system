using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Add / edit a clinic (SuperAdmin only).
    /// All validation and persistence is done by <see cref="ClinicBLL"/>.
    /// </summary>
    public sealed class ClinicEditForm : Form
    {
        private readonly Clinic _clinic;
        private readonly bool _isNew;

        private readonly Label _lblTitle;
        private readonly Label _lblName;
        private readonly Label _lblAddress;
        private readonly Label _lblPhone;
        private readonly Label _lblLogo;
        private readonly Label _lblError;
        private readonly TextBox _txtName;
        private readonly TextBox _txtAddress;
        private readonly TextBox _txtPhone;
        private readonly TextBox _txtLogo;
        private readonly Button _btnBrowse;
        private readonly CheckBox _chkActive;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;

        private bool _busy;

        /// <summary>Creates the dialog. Pass null to add a new clinic.</summary>
        public ClinicEditForm(Clinic? clinic)
        {
            _isNew = clinic == null || clinic.ClinicID <= 0;
            _clinic = clinic == null
                ? new Clinic { IsActive = true }
                : new Clinic
                {
                    ClinicID = clinic.ClinicID,
                    ClinicName = clinic.ClinicName,
                    Address = clinic.Address,
                    Phone = clinic.Phone,
                    LogoPath = clinic.LogoPath,
                    IsActive = clinic.IsActive
                };

            Text = L.T(_isNew ? "clinics.add" : "clinics.edit");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(520, 500);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 60,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = L.T(_isNew ? "clinics.add" : "clinics.edit"),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            _lblName = CreateFieldLabel();
            _lblAddress = CreateFieldLabel();
            _lblPhone = CreateFieldLabel();
            _lblLogo = CreateFieldLabel();

            _lblError = new Label
            {
                Text = string.Empty,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _txtName = new TextBox { Dock = DockStyle.Fill, MaxLength = ClinicBLL.MaxNameLength };
            _txtAddress = new TextBox { Dock = DockStyle.Fill, MaxLength = ClinicBLL.MaxAddressLength };
            _txtPhone = new TextBox { Dock = DockStyle.Fill, MaxLength = ClinicBLL.MaxPhoneLength };
            _txtLogo = new TextBox { Dock = DockStyle.Fill };
            UiStyle.StyleTextBox(_txtName);
            UiStyle.StyleTextBox(_txtAddress);
            UiStyle.StyleTextBox(_txtPhone);
            UiStyle.StyleTextBox(_txtLogo);

            _btnBrowse = new RoundedButton
            {
                Text = L.T("common.browse"),
                Width = 100,
                Dock = DockStyle.Fill,
                Margin = new Padding(3, 0, 0, 0)
            };
            UiStyle.StyleSecondaryButton(_btnBrowse);
            _btnBrowse.Click += OnBrowseClick;

            _chkActive = new CheckBox
            {
                Text = L.T("clinics.isActive"),
                Checked = _clinic.IsActive,
                AutoSize = true,
                Margin = new Padding(0, 10, 0, 0)
            };
            UiStyle.StyleTextBox(_chkActive);

            _btnSave = new RoundedButton { Text = L.T("common.save"), Width = 120 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSave, _btnCancel);

            var logoRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            logoRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            logoRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108F));
            logoRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            logoRow.Controls.Add(_txtLogo, 0, 0);
            logoRow.Controls.Add(_btnBrowse, 1, 0);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 10,
                Padding = new Padding(24, 18, 24, 18),
                BackColor = UiStyle.White
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));          // name label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));     // name box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));          // address label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));     // address box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));          // phone label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));     // phone box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));          // logo label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));     // logo row
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));     // active + error
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));     // spacer

            layout.Controls.Add(_lblName, 0, 0);
            layout.Controls.Add(_txtName, 0, 1);
            layout.Controls.Add(_lblAddress, 0, 2);
            layout.Controls.Add(_txtAddress, 0, 3);
            layout.Controls.Add(_lblPhone, 0, 4);
            layout.Controls.Add(_txtPhone, 0, 5);
            layout.Controls.Add(_lblLogo, 0, 6);
            layout.Controls.Add(logoRow, 0, 7);

            var statePanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            _lblError.Dock = DockStyle.Bottom;
            _lblError.Height = 26;
            statePanel.Controls.Add(_lblError);
            statePanel.Controls.Add(_chkActive);
            layout.Controls.Add(statePanel, 0, 8);

            Controls.Add(layout);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            _txtName.Text = _clinic.ClinicName;
            _txtAddress.Text = _clinic.Address ?? string.Empty;
            _txtPhone.Text = _clinic.Phone ?? string.Empty;
            _txtLogo.Text = _clinic.LogoPath ?? string.Empty;
        }

        /// <summary>The saved clinic (available after a successful save).</summary>
        public Clinic SavedClinic => _clinic;

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);
            _txtName.Focus();
        }

        private void OnBrowseClick(object? sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = L.T("clinics.logo"),
                Filter = L.T("common.imageFilter"),
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) == DialogResult.OK)
                _txtLogo.Text = dialog.FileName;
        }

        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            if (string.IsNullOrWhiteSpace(_txtName.Text))
            {
                _lblError.Text = L.T("clinics.validation.nameRequired");
                _txtName.Focus();
                return;
            }

            _clinic.ClinicName = _txtName.Text;
            _clinic.Address = _txtAddress.Text;
            _clinic.Phone = _txtPhone.Text;
            _clinic.LogoPath = _txtLogo.Text;
            _clinic.IsActive = _chkActive.Checked;

            SetBusy(true);
            try
            {
                ServiceResult<Clinic> result = await ClinicBLL.SaveAsync(_clinic);

                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    return;
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Saving the clinic failed unexpectedly.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _txtName.Enabled = !busy;
            _txtAddress.Enabled = !busy;
            _txtPhone.Enabled = !busy;
            _txtLogo.Enabled = !busy;
            _btnBrowse.Enabled = !busy;
            _chkActive.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnCancel.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void ApplyLanguage()
        {
            Text = L.T(_isNew ? "clinics.add" : "clinics.edit");
            _lblTitle.Text = Text;
            _lblName.Text = L.T("clinics.name");
            _lblAddress.Text = L.T("clinics.address");
            _lblPhone.Text = L.T("clinics.phone");
            _lblLogo.Text = L.T("clinics.logo");
            _chkActive.Text = L.T("clinics.isActive");
            _btnBrowse.Text = L.T("common.browse");
            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblError.TextAlign = alignment;

            Localization.ApplyRtl(this);
        }

        private static Label CreateFieldLabel()
        {
            var label = new Label
            {
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 6, 0, 4)
            };
            UiStyle.StyleFieldLabel(label);
            label.Font = UiStyle.BoldFont;
            return label;
        }
    }
}
