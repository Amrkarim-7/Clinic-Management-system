using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Settings screen (Stage 5, part B).
    ///
    /// The screen is a vertical stack of independent cards and EVERY card saves
    /// its own section, so changing the logo never rewrites the working hours:
    ///
    ///  - Personal preferences (every role): theme, language, 12h / 24h clock.
    ///  - Clinic information (Doctor only): name, phone, short address.
    ///  - Clinic logo (Doctor only): preview, JPG / PNG up to 2 MB, remove.
    ///  - Working schedule (Doctor only): 7 days, day off, shift 1 + optional
    ///    shift 2, times shown in the personal 12h / 24h format.
    ///  - Appointment duration (Doctor only): slot length in minutes.
    ///  - Doctor profile (Doctor only): specialty, bio, experience + photo.
    ///  - Website images (Doctor only): 4 gallery slots with preview / replace /
    ///    remove, separate from the logo.
    ///  - Location (Doctor only): detailed address, Google Maps link, latitude,
    ///    longitude, Google Place ID.
    ///  - Prices (Doctor only): examination and follow-up price.
    ///  - Google rating (Doctor only): stored values (read only), the note that
    ///    automatic sync comes later, and manual temporary values.
    ///  - Printing / account recovery / backup: the existing Doctor / SuperAdmin
    ///    cards, each with its own save button.
    ///
    /// Rules:
    ///  - no SQL here: every read / write goes through <see cref="ClinicSettingsBLL"/>,
    ///    <see cref="SettingsBLL"/> or <see cref="RecoveryKeyBLL"/>,
    ///  - the clinic is always the session clinic (a Doctor cannot target another
    ///    clinic); a SuperAdmin has no clinic and therefore sees no clinic cards,
    ///  - every text comes from the localization dictionary and the whole layout
    ///    flips with the language (RTL / LTR),
    ///  - database work is asynchronous, so the screen never freezes.
    /// </summary>
    public sealed class SettingsControl : BaseUserControl
    {
        /// <summary>One titled card with its own body and save button(s).</summary>
        private sealed class SettingsCard
        {
            public SettingsCard(string titleKey, Panel panel, Label title, TableLayoutPanel body)
            {
                TitleKey = titleKey;
                Panel = panel;
                Title = title;
                Body = body;
            }

            public string TitleKey { get; }

            public Panel Panel { get; }

            public Label Title { get; }

            public TableLayoutPanel Body { get; }
        }

        // ------------------------------------------------------------------
        //  State
        // ------------------------------------------------------------------
        private Clinic? _general;
        private Clinic? _location;
        private Clinic? _prices;
        private Clinic? _doctorProfile;

        private readonly List<ClinicMedia> _media = new List<ClinicMedia>();
        private readonly List<ClinicScheduleShift> _schedule = new List<ClinicScheduleShift>();

        private byte[]? _pendingLogoBytes;
        private string? _pendingLogoContentType;
        private bool _hasStoredLogo;

        private byte[]? _pendingPhotoBytes;
        private string? _pendingPhotoContentType;
        private bool _hasStoredPhoto;

        private bool _loading;
        private bool _saving;
        private bool _enabled = true;

        /// <summary>Every localized text, re-applied when the language changes.</summary>
        private readonly List<(string Key, Action<string> Apply)> _localized =
            new List<(string Key, Action<string> Apply)>();

        // ------------------------------------------------------------------
        //  Shell controls
        // ------------------------------------------------------------------
        private readonly Label _lblTitle;
        private readonly Label _lblNoClinic;
        private readonly Label _lblStatus;

        // ------------------------------------------------------------------
        //  Cards
        // ------------------------------------------------------------------
        private SettingsCard _personalCard = null!;
        private SettingsCard _generalCard = null!;
        private SettingsCard _logoCard = null!;
        private SettingsCard _scheduleCard = null!;
        private SettingsCard _slotCard = null!;
        private SettingsCard _doctorCard = null!;
        private SettingsCard _mediaCard = null!;
        private SettingsCard _locationCard = null!;
        private SettingsCard _pricesCard = null!;
        private SettingsCard _googleCard = null!;
        private SettingsCard _printingCard = null!;
        private SettingsCard _recoveryCard = null!;
        private SettingsCard _backupCard = null!;

        private readonly List<SettingsCard> _clinicCards = new List<SettingsCard>();

        // Personal card.
        private ThemePickerControl _themePicker = null!;
        private ComboBox _cmbLanguage = null!;
        private ComboBox _cmbTimeFormat = null!;
        private Button _btnSavePersonal = null!;

        // Clinic information.
        private TextBox _txtName = null!;
        private TextBox _txtPhone = null!;
        private TextBox _txtAddress = null!;
        private Button _btnSaveGeneral = null!;

        // Logo.
        private PictureBox _picLogo = null!;
        private Label _lblLogoEmpty = null!;
        private Button _btnChooseLogo = null!;
        private Button _btnSaveLogo = null!;
        private Button _btnRemoveLogo = null!;

        // Schedule.
        private readonly Label[] _lblDay = new Label[7];
        private readonly CheckBox[] _chkDayOff = new CheckBox[7];
        private readonly CheckBox[] _chkSecondShift = new CheckBox[7];
        private readonly DateTimePicker[] _dtpShift1From = new DateTimePicker[7];
        private readonly DateTimePicker[] _dtpShift1To = new DateTimePicker[7];
        private readonly DateTimePicker[] _dtpShift2From = new DateTimePicker[7];
        private readonly DateTimePicker[] _dtpShift2To = new DateTimePicker[7];
        private Button _btnSaveSchedule = null!;

        // Slot duration.
        private NumericUpDown _numSlotMinutes = null!;
        private Button _btnSaveSlot = null!;

        // Doctor profile.
        private TextBox _txtSpecialty = null!;
        private TextBox _txtBio = null!;
        private TextBox _txtExperience = null!;
        private Button _btnSaveDoctor = null!;
        private PictureBox _picDoctor = null!;
        private Label _lblPhotoEmpty = null!;
        private Button _btnChoosePhoto = null!;
        private Button _btnSavePhoto = null!;
        private Button _btnRemovePhoto = null!;

        // Website images.
        private readonly PictureBox[] _picMedia = new PictureBox[ClinicSettingsBLL.MaxMediaImages];
        private readonly Label[] _lblMedia = new Label[ClinicSettingsBLL.MaxMediaImages];
        private readonly Button[] _btnMediaChoose = new Button[ClinicSettingsBLL.MaxMediaImages];
        private readonly Button[] _btnMediaRemove = new Button[ClinicSettingsBLL.MaxMediaImages];

        // Location.
        private TextBox _txtLocationAddress = null!;
        private TextBox _txtMapsUrl = null!;
        private TextBox _txtLatitude = null!;
        private TextBox _txtLongitude = null!;
        private TextBox _txtPlaceId = null!;
        private Button _btnSaveLocation = null!;

        // Prices.
        private NumericUpDown _numExamPrice = null!;
        private NumericUpDown _numFollowUpPrice = null!;
        private Button _btnSavePrices = null!;

        // Google rating.
        private Label _lblGoogleRatingValue = null!;
        private Label _lblGoogleReviewsValue = null!;
        private Label _lblGoogleSyncValue = null!;
        private NumericUpDown _numManualRating = null!;
        private NumericUpDown _numManualReviews = null!;
        private Button _btnSaveGoogle = null!;

        // Printing.
        private ComboBox _cmbInvoicePrinter = null!;
        private ComboBox _cmbReceiptPrinter = null!;
        private CheckBox _chkA4 = null!;
        private Button _btnReloadPrinters = null!;
        private Button _btnSavePrinting = null!;

        // Account recovery.
        private Label _lblRecoveryHint = null!;
        private Button _btnNewRecoveryKey = null!;

        // Backup.
        private CheckBox _chkAutoBackup = null!;
        private TextBox _txtBackupFolder = null!;
        private Button _btnBrowseFolder = null!;
        private Button _btnSaveBackup = null!;

        public SettingsControl()
        {
            _lblTitle = new Label
            {
                AutoSize = true,
                Font = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 8)
            };

            _lblNoClinic = new Label
            {
                Text = L.T("settings.noClinic"),
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 40,
                Visible = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 0, 8)
            };
            UiStyle.StyleDangerLabel(_lblNoClinic);
            _lblNoClinic.AutoSize = false;

            _lblStatus = new Label
            {
                Text = string.Empty,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Height = 28,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                TextAlign = ContentAlignment.MiddleLeft
            };

            BuildPersonalCard();
            BuildGeneralCard();
            BuildLogoCard();
            BuildScheduleCard();
            BuildSlotCard();
            BuildDoctorCard();
            BuildMediaCard();
            BuildLocationCard();
            BuildPricesCard();
            BuildGoogleCard();
            BuildPrintingCard();
            BuildRecoveryCard();
            BuildBackupCard();

            // ---------------- Layout ----------------
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                BackColor = UiStyle.Background,
                Padding = new Padding(0)
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            AddBodyRow(body, _personalCard.Panel);
            AddBodyRow(body, _generalCard.Panel);
            AddBodyRow(body, _logoCard.Panel);
            AddBodyRow(body, _scheduleCard.Panel);
            AddBodyRow(body, _slotCard.Panel);
            AddBodyRow(body, _doctorCard.Panel);
            AddBodyRow(body, _mediaCard.Panel);
            AddBodyRow(body, _locationCard.Panel);
            AddBodyRow(body, _pricesCard.Panel);
            AddBodyRow(body, _googleCard.Panel);
            AddBodyRow(body, _printingCard.Panel);
            AddBodyRow(body, _recoveryCard.Panel);
            AddBodyRow(body, _backupCard.Panel);

            var scroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = UiStyle.Background,
                Padding = new Padding(0, 0, 8, 0)
            };
            scroll.Controls.Add(body);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // title
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // no clinic hint
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // scrollable cards
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // status line

            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(_lblNoClinic, 0, 1);
            root.Controls.Add(scroll, 0, 2);
            root.Controls.Add(_lblStatus, 0, 3);

            Controls.Add(root);

            ApplyLanguage();
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "settings.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        private bool CanManageClinic => Can(Permission.SettingsManage) && HasClinic;

        // ------------------------------------------------------------------
        //  Card builders
        // ------------------------------------------------------------------
        private void BuildPersonalCard()
        {
            _themePicker = new ThemePickerControl { Dock = DockStyle.Fill };
            _themePicker.ThemeSelected += OnThemeSelected;

            _cmbLanguage = new ComboBox { Dock = DockStyle.Fill };
            UiStyle.StyleTextBox(_cmbLanguage);
            _cmbLanguage.Items.Add(L.T("common.arabic"));
            _cmbLanguage.Items.Add(L.T("common.english"));
            _cmbLanguage.SelectedIndex = 0;

            _cmbTimeFormat = new ComboBox { Dock = DockStyle.Fill };
            UiStyle.StyleTextBox(_cmbTimeFormat);
            _cmbTimeFormat.Items.Add(L.T("settings.timeFormat12"));
            _cmbTimeFormat.Items.Add(L.T("settings.timeFormat24"));
            _cmbTimeFormat.SelectedIndex = 0;

            _btnSavePersonal = CreateCardButton("common.save", primary: true);
            _btnSavePersonal.Click += OnSavePersonalClick;

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, BuildFieldRow(CreateLabel("settings.theme"), _themePicker));
            AddBodyRow(body, CreateLabel("settings.themeHint", hint: true));
            AddBodyRow(body, BuildFieldRow(CreateLabel("settings.defaultLanguage"), _cmbLanguage));
            AddBodyRow(body, BuildFieldRow(CreateLabel("settings.timeFormat"), _cmbTimeFormat));
            AddBodyRow(body, CreateLabel("settings.personalHint", hint: true));
            AddBodyRow(body, CreateButtonRow(_btnSavePersonal));

            _personalCard = CreateCard("settings.personalSection", body);
        }

        private void BuildGeneralCard()
        {
            _txtName = CreateTextBox(ClinicBLL.MaxNameLength);
            _txtPhone = CreateTextBox(ClinicBLL.MaxPhoneLength);
            _txtAddress = CreateTextBox(ClinicBLL.MaxAddressLength);

            _btnSaveGeneral = CreateCardButton("common.save", primary: true);
            _btnSaveGeneral.Click += OnSaveGeneralClick;

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinics.name"), _txtName));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinics.phone"), _txtPhone));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.addressShort"), _txtAddress));
            AddBodyRow(body, CreateButtonRow(_btnSaveGeneral));

            _generalCard = CreateCard("clinicsettings.general", body);
            _clinicCards.Add(_generalCard);
        }

        private void BuildLogoCard()
        {
            _picLogo = CreatePictureBox(150, 150);
            _lblLogoEmpty = CreateEmptyImageLabel(150);

            _btnChooseLogo = CreateCardButton("clinicsettings.chooseImage");
            _btnChooseLogo.Click += OnChooseLogoClick;

            _btnSaveLogo = CreateCardButton("clinicsettings.saveLogo", primary: true);
            _btnSaveLogo.Click += OnSaveLogoClick;

            _btnRemoveLogo = CreateCardButton("clinicsettings.removeLogo", danger: true);
            _btnRemoveLogo.Click += OnRemoveLogoClick;

            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.Transparent,
                Margin = new Padding(14, 0, 0, 0)
            };
            buttons.Controls.Add(_lblLogoEmpty);
            buttons.Controls.Add(_btnChooseLogo);
            buttons.Controls.Add(_btnSaveLogo);
            buttons.Controls.Add(_btnRemoveLogo);

            var preview = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            preview.Controls.Add(_picLogo);
            preview.Controls.Add(buttons);

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, preview);
            AddBodyRow(body, CreateLabel("clinicsettings.logoCardHint", hint: true));

            _logoCard = CreateCard("clinicsettings.logoTitle", body);
            _clinicCards.Add(_logoCard);
        }

        private void BuildScheduleCard()
        {
            _btnSaveSchedule = CreateCardButton("common.save", primary: true);
            _btnSaveSchedule.Click += OnSaveScheduleClick;

            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 7,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F)); // day
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F)); // day off
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));   // shift 1 from
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));   // shift 1 to
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F)); // second shift
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));   // shift 2 from
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));   // shift 2 to
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label shift1Header = CreateLabel("clinicsettings.shift1");
            shift1Header.TextAlign = ContentAlignment.MiddleCenter;
            shift1Header.Dock = DockStyle.Fill;
            grid.Controls.Add(shift1Header, 2, 0);
            grid.SetColumnSpan(shift1Header, 2);

            Label shift2Header = CreateLabel("clinicsettings.shift2");
            shift2Header.TextAlign = ContentAlignment.MiddleCenter;
            shift2Header.Dock = DockStyle.Fill;
            grid.Controls.Add(shift2Header, 5, 0);
            grid.SetColumnSpan(shift2Header, 2);

            for (int day = 0; day < 7; day++)
            {
                int row = day + 1;
                grid.RowCount = row + 1;
                grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                _lblDay[day] = CreateLabel(DayKey(day));
                _lblDay[day].Anchor = AnchorStyles.Left;
                grid.Controls.Add(_lblDay[day], 0, row);

                _chkDayOff[day] = CreateCheckBox("clinicsettings.dayOff");
                _chkDayOff[day].Anchor = AnchorStyles.Left;
                int capturedDay = day;
                _chkDayOff[day].CheckedChanged += (_, _) => UpdateScheduleRowState(capturedDay);
                grid.Controls.Add(_chkDayOff[day], 1, row);

                _dtpShift1From[day] = CreateTimePicker();
                _dtpShift1To[day] = CreateTimePicker();
                grid.Controls.Add(_dtpShift1From[day], 2, row);
                grid.Controls.Add(_dtpShift1To[day], 3, row);

                _chkSecondShift[day] = CreateCheckBox("clinicsettings.secondShift");
                _chkSecondShift[day].Anchor = AnchorStyles.Left;
                _chkSecondShift[day].CheckedChanged += (_, _) => UpdateScheduleRowState(capturedDay);
                grid.Controls.Add(_chkSecondShift[day], 4, row);

                _dtpShift2From[day] = CreateTimePicker();
                _dtpShift2To[day] = CreateTimePicker();
                grid.Controls.Add(_dtpShift2From[day], 5, row);
                grid.Controls.Add(_dtpShift2To[day], 6, row);

                // Defaults shown when the clinic has no row for that day.
                SetTime(_dtpShift1From[day], new TimeSpan(8, 0, 0));
                SetTime(_dtpShift1To[day], new TimeSpan(21, 45, 0));
                SetTime(_dtpShift2From[day], new TimeSpan(17, 0, 0));
                SetTime(_dtpShift2To[day], new TimeSpan(21, 45, 0));
            }

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, grid);
            AddBodyRow(body, CreateLabel("clinicsettings.scheduleCardHint", hint: true));
            AddBodyRow(body, CreateButtonRow(_btnSaveSchedule));

            _scheduleCard = CreateCard("clinicsettings.schedule", body);
            _clinicCards.Add(_scheduleCard);
        }

        private void BuildSlotCard()
        {
            _numSlotMinutes = CreateNumberInput(
                ClinicSettingsBLL.MinSlotMinutes,
                ClinicSettingsBLL.MaxSlotMinutes,
                0,
                5,
                160);
            _numSlotMinutes.Value = ClinicSettingsBLL.DefaultSlotMinutes;

            _btnSaveSlot = CreateCardButton("common.save", primary: true);
            _btnSaveSlot.Click += OnSaveSlotClick;

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.slotMinutes"), _numSlotMinutes));
            AddBodyRow(body, CreateLabel("clinicsettings.slotCardHint", hint: true));
            AddBodyRow(body, CreateButtonRow(_btnSaveSlot));

            _slotCard = CreateCard("clinicsettings.slotTitle", body);
            _clinicCards.Add(_slotCard);
        }

        private void BuildDoctorCard()
        {
            _txtSpecialty = CreateTextBox(ClinicSettingsBLL.MaxSpecialtyLength);
            _txtBio = CreateTextBox(ClinicSettingsBLL.MaxProfileTextLength, multiline: true);
            _txtExperience = CreateTextBox(ClinicSettingsBLL.MaxProfileTextLength, multiline: true);

            _btnSaveDoctor = CreateCardButton("common.save", primary: true);
            _btnSaveDoctor.Click += OnSaveDoctorClick;

            _picDoctor = CreatePictureBox(130, 130);
            _lblPhotoEmpty = CreateEmptyImageLabel(130);

            _btnChoosePhoto = CreateCardButton("clinicsettings.chooseImage");
            _btnChoosePhoto.Click += OnChoosePhotoClick;

            _btnSavePhoto = CreateCardButton("clinicsettings.savePhoto", primary: true);
            _btnSavePhoto.Click += OnSavePhotoClick;

            _btnRemovePhoto = CreateCardButton("clinicsettings.removePhoto", danger: true);
            _btnRemovePhoto.Click += OnRemovePhotoClick;

            var photoButtons = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.Transparent,
                Margin = new Padding(14, 0, 0, 0)
            };
            photoButtons.Controls.Add(_lblPhotoEmpty);
            photoButtons.Controls.Add(_btnChoosePhoto);
            photoButtons.Controls.Add(_btnSavePhoto);
            photoButtons.Controls.Add(_btnRemovePhoto);

            var photoRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            photoRow.Controls.Add(_picDoctor);
            photoRow.Controls.Add(photoButtons);

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.specialty"), _txtSpecialty));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.bio"), _txtBio));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.experience"), _txtExperience));
            AddBodyRow(body, CreateLabel("clinicsettings.doctorCardHint", hint: true));
            AddBodyRow(body, CreateButtonRow(_btnSaveDoctor));
            AddBodyRow(body, photoRow);
            AddBodyRow(body, CreateLabel("clinicsettings.photoCardHint", hint: true));

            _doctorCard = CreateCard("clinicsettings.doctor", body);
            _clinicCards.Add(_doctorCard);
        }

        private void BuildMediaCard()
        {
            var host = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };

            for (int index = 0; index < ClinicSettingsBLL.MaxMediaImages; index++)
            {
                int order = index + 1;

                _picMedia[index] = CreatePictureBox(170, 110);

                _lblMedia[index] = new Label
                {
                    AutoSize = false,
                    Dock = DockStyle.Fill,
                    Height = 20,
                    Font = UiStyle.SmallFont,
                    ForeColor = UiStyle.TextMuted,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Margin = new Padding(0)
                };

                _btnMediaChoose[index] = new RoundedButton
                {
                    Width = 80,
                    Height = 32,
                    Margin = new Padding(0, 0, 6, 0)
                };
                UiStyle.StyleSecondaryButton(_btnMediaChoose[index]);
                _btnMediaChoose[index].Click += async (_, _) => await ChooseMediaAsync(order);

                _btnMediaRemove[index] = new RoundedButton
                {
                    Width = 80,
                    Height = 32,
                    Margin = new Padding(0)
                };
                UiStyle.StyleDangerButton(_btnMediaRemove[index]);
                _btnMediaRemove[index].Click += async (_, _) => await RemoveMediaAsync(order);

                var buttons = CreateButtonRow(_btnMediaChoose[index], _btnMediaRemove[index]);

                var slot = new TableLayoutPanel
                {
                    Width = 182,
                    Height = 176,
                    ColumnCount = 1,
                    RowCount = 3,
                    BackColor = Color.Transparent,
                    Margin = new Padding(0, 0, 10, 10)
                };
                slot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                slot.RowStyles.Add(new RowStyle(SizeType.Absolute, 116F));
                slot.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
                slot.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
                slot.Controls.Add(_picMedia[index], 0, 0);
                slot.Controls.Add(_lblMedia[index], 0, 1);
                slot.Controls.Add(buttons, 0, 2);

                host.Controls.Add(slot);
            }

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, host);
            AddBodyRow(body, CreateLabel("clinicsettings.mediaCardHint", hint: true));

            _mediaCard = CreateCard("clinicsettings.mediaTitle", body);
            _clinicCards.Add(_mediaCard);
        }

        private void BuildLocationCard()
        {
            _txtLocationAddress = CreateTextBox(ClinicSettingsBLL.MaxAddressTextLength, multiline: true);
            _txtMapsUrl = CreateTextBox(ClinicSettingsBLL.MaxMapsUrlLength);
            _txtLatitude = CreateTextBox(30);
            _txtLongitude = CreateTextBox(30);
            _txtPlaceId = CreateTextBox(ClinicSettingsBLL.MaxPlaceIdLength);

            _btnSaveLocation = CreateCardButton("common.save", primary: true);
            _btnSaveLocation.Click += OnSaveLocationClick;

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.addressText"), _txtLocationAddress));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.mapsUrl"), _txtMapsUrl));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.latitude"), _txtLatitude));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.longitude"), _txtLongitude));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.placeId"), _txtPlaceId));
            AddBodyRow(body, CreateLabel("clinicsettings.locationCardHint", hint: true));
            AddBodyRow(body, CreateButtonRow(_btnSaveLocation));

            _locationCard = CreateCard("clinicsettings.location", body);
            _clinicCards.Add(_locationCard);
        }

        private void BuildPricesCard()
        {
            _numExamPrice = CreateNumberInput(0m, ClinicSettingsBLL.MaxPrice, 2, 50m, 180);
            _numFollowUpPrice = CreateNumberInput(0m, ClinicSettingsBLL.MaxPrice, 2, 50m, 180);

            _btnSavePrices = CreateCardButton("common.save", primary: true);
            _btnSavePrices.Click += OnSavePricesClick;

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.examPrice"), _numExamPrice));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.followUpPrice"), _numFollowUpPrice));
            AddBodyRow(body, CreateLabel("clinicsettings.pricesCardHint", hint: true));
            AddBodyRow(body, CreateButtonRow(_btnSavePrices));

            _pricesCard = CreateCard("clinicsettings.prices", body);
            _clinicCards.Add(_pricesCard);
        }

        private void BuildGoogleCard()
        {
            _lblGoogleRatingValue = CreateValueLabel();
            _lblGoogleReviewsValue = CreateValueLabel();
            _lblGoogleSyncValue = CreateValueLabel();

            _numManualRating = CreateNumberInput(0m, 5m, 1, 0.1m, 140);
            _numManualReviews = CreateNumberInput(0m, 10000000m, 0, 1m, 140);

            _btnSaveGoogle = CreateCardButton("common.save", primary: true);
            _btnSaveGoogle.Click += OnSaveGoogleClick;

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.ratingStored"), _lblGoogleRatingValue));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.reviewCountStored"), _lblGoogleReviewsValue));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.lastSync"), _lblGoogleSyncValue));
            AddBodyRow(body, CreateLabel("clinicsettings.autoSyncNote", hint: true));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.manualRating"), _numManualRating));
            AddBodyRow(body, BuildFieldRow(CreateLabel("clinicsettings.manualReviewCount"), _numManualReviews));
            AddBodyRow(body, CreateButtonRow(_btnSaveGoogle));

            _googleCard = CreateCard("clinicsettings.googleTitle", body);
            _clinicCards.Add(_googleCard);
        }

        private void BuildPrintingCard()
        {
            _cmbInvoicePrinter = new ComboBox { Dock = DockStyle.Fill };
            UiStyle.StyleTextBox(_cmbInvoicePrinter);

            _cmbReceiptPrinter = new ComboBox { Dock = DockStyle.Fill };
            UiStyle.StyleTextBox(_cmbReceiptPrinter);

            _chkA4 = CreateCheckBox("settings.a4");

            _btnReloadPrinters = CreateCardButton("settings.reloadPrinters");
            _btnReloadPrinters.Click += async (_, _) => await RunSafeAsync(LoadPrintersAsync);

            _btnSavePrinting = CreateCardButton("common.save", primary: true);
            _btnSavePrinting.Click += OnSavePrintingClick;

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, BuildFieldRow(CreateLabel("settings.invoicePrinter"), _cmbInvoicePrinter));
            AddBodyRow(body, BuildFieldRow(CreateLabel("settings.receiptPrinter"), _cmbReceiptPrinter));
            AddBodyRow(body, _chkA4);
            AddBodyRow(body, CreateLabel("settings.printersHint", hint: true));
            AddBodyRow(body, CreateButtonRow(_btnSavePrinting, _btnReloadPrinters));

            _printingCard = CreateCard("settings.printer", body);
            _clinicCards.Add(_printingCard);
        }

        private void BuildRecoveryCard()
        {
            _lblRecoveryHint = CreateLabel("recovery.settingsHint", hint: true);

            _btnNewRecoveryKey = CreateCardButton("recovery.generateNew");
            _btnNewRecoveryKey.Click += OnNewRecoveryKeyClick;

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, _lblRecoveryHint);
            AddBodyRow(body, CreateButtonRow(_btnNewRecoveryKey));

            _recoveryCard = CreateCard("recovery.section", body);
            _clinicCards.Add(_recoveryCard);
        }

        private void BuildBackupCard()
        {
            _chkAutoBackup = CreateCheckBox("settings.autoBackup");

            _txtBackupFolder = CreateTextBox(SettingsBLL.MaxBackupFolderLength);

            _btnBrowseFolder = CreateCardButton("settings.folderBrowse");
            _btnBrowseFolder.Click += OnBrowseFolderClick;

            _btnSaveBackup = CreateCardButton("common.save", primary: true);
            _btnSaveBackup.Click += OnSaveBackupClick;

            var folderRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 158F));
            folderRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            folderRow.Controls.Add(_txtBackupFolder, 0, 0);
            folderRow.Controls.Add(_btnBrowseFolder, 1, 0);

            TableLayoutPanel body = CreateCardBody();
            AddBodyRow(body, _chkAutoBackup);
            AddBodyRow(body, BuildFieldRow(CreateLabel("settings.backupFolder"), folderRow));
            AddBodyRow(body, CreateLabel("settings.backupHint", hint: true));
            AddBodyRow(body, CreateButtonRow(_btnSaveBackup));

            _backupCard = CreateCard("settings.autoBackup", body);
        }

        // ------------------------------------------------------------------
        //  Card / layout helpers
        // ------------------------------------------------------------------
        private static TableLayoutPanel CreateCardBody()
        {
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 0,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            return body;
        }

        private static SettingsCard CreateCard(string titleKey, TableLayoutPanel body)
        {
            var title = new Label
            {
                AutoSize = true,
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.Maroon,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 10)
            };

            var panel = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiStyle.CardBackground,
                Padding = new Padding(18, 14, 18, 16),
                Margin = new Padding(0, 0, 0, 12)
            };
            UiStyle.StyleCard(panel);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Color.Transparent
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(title, 0, 0);
            layout.Controls.Add(body, 0, 1);

            panel.Controls.Add(layout);

            var card = new SettingsCard(titleKey, panel, title, body);
            return card;
        }

        /// <summary>Adds one row to a one-column table (card body / page body).</summary>
        private static void AddBodyRow(TableLayoutPanel table, Control control)
        {
            int row = table.RowStyles.Count;
            table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(control, 0, row);
        }

        private static TableLayoutPanel BuildFieldRow(Label label, Control control)
        {
            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 2, 0, 2)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200F));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(label, 0, 0);
            table.Controls.Add(control, 1, 0);
            return table;
        }

        private static FlowLayoutPanel CreateButtonRow(params Control[] controls)
        {
            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };

            foreach (Control control in controls)
                flow.Controls.Add(control);

            return flow;
        }

        // ------------------------------------------------------------------
        //  Control factories (localized)
        // ------------------------------------------------------------------
        private Label CreateLabel(string key, bool hint = false)
        {
            var label = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 8, 8, 4)
            };

            if (hint)
            {
                UiStyle.StyleHintLabel(label);
                label.Margin = new Padding(0, 4, 0, 4);
            }
            else
            {
                UiStyle.StyleFieldLabel(label);
                label.Font = UiStyle.BoldFont;
            }

            _localized.Add((key, text => label.Text = text));
            label.Text = L.T(key);
            return label;
        }

        private Button CreateCardButton(string key, bool primary = false, bool danger = false)
        {
            var button = new RoundedButton
            {
                Text = L.T(key),
                AutoSize = false,
                Width = 150,
                Height = 36,
                Margin = new Padding(0, 8, 8, 0)
            };

            if (danger) UiStyle.StyleDangerButton(button);
            else if (primary) UiStyle.StylePrimaryButton(button);
            else UiStyle.StyleSecondaryButton(button);

            _localized.Add((key, text => button.Text = text));
            return button;
        }

        private CheckBox CreateCheckBox(string key)
        {
            var checkBox = new CheckBox
            {
                AutoSize = true,
                Margin = new Padding(0, 8, 8, 4)
            };
            UiStyle.StyleTextBox(checkBox);

            _localized.Add((key, text => checkBox.Text = text));
            checkBox.Text = L.T(key);
            return checkBox;
        }

        private static TextBox CreateTextBox(int maxLength, bool multiline = false)
        {
            var textBox = new TextBox
            {
                MaxLength = maxLength,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Height = multiline ? 84 : 30,
                Multiline = multiline,
                ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None,
                AcceptsReturn = multiline
            };
            UiStyle.StyleTextBox(textBox);
            if (multiline)
            {
                textBox.Height = 84;
                textBox.AutoSize = false;
            }
            return textBox;
        }

        private static NumericUpDown CreateNumberInput(
            decimal minimum,
            decimal maximum,
            int decimals,
            decimal increment,
            int width)
        {
            var input = new NumericUpDown
            {
                Minimum = minimum,
                Maximum = maximum,
                DecimalPlaces = decimals,
                Increment = increment,
                Width = width,
                Anchor = AnchorStyles.Left,
                ThousandsSeparator = true,
                TextAlign = HorizontalAlignment.Left,
                Margin = new Padding(0, 4, 0, 4)
            };
            UiStyle.StyleTextBox(input);
            return input;
        }

        private static DateTimePicker CreateTimePicker()
        {
            var picker = new DateTimePicker
            {
                Dock = DockStyle.Fill,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = Localization.TimePattern,
                ShowUpDown = true,
                Margin = new Padding(2, 4, 2, 4)
            };
            return picker;
        }

        private static PictureBox CreatePictureBox(int width, int height)
        {
            return new PictureBox
            {
                Width = width,
                Height = height,
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                Margin = new Padding(0, 0, 0, 0)
            };
        }

        private static Label CreateEmptyImageLabel(int width)
        {
            return new Label
            {
                Text = string.Empty,
                AutoSize = false,
                Width = width,
                Height = 22,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 0, 6)
            };
        }

        private static Label CreateValueLabel()
        {
            return new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Height = 30,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                BackColor = UiStyle.MaroonSoft,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 2, 0, 2)
            };
        }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.SettingsPersonalView))
            {
                DenyAccess();
                SetEnabledState(false);
                return;
            }

            ApplyCardVisibility();
            await RunSafeAsync(LoadDataAsync);
        }

        private void ApplyCardVisibility()
        {
            bool canManage = CanManageClinic;
            bool canBackup = Can(Permission.BackupRestore);

            foreach (SettingsCard card in _clinicCards)
                card.Panel.Visible = canManage;

            _printingCard.Panel.Visible = canManage;
            _recoveryCard.Panel.Visible = canManage && RecoveryKeyBLL.CanUseRecoveryKey(Session.Role);
            _backupCard.Panel.Visible = canBackup;
            _lblNoClinic.Visible = Can(Permission.SettingsManage) && !HasClinic;
        }

        // ------------------------------------------------------------------
        //  Data loading
        // ------------------------------------------------------------------
        private async Task LoadDataAsync()
        {
            if (_loading) return;

            _loading = true;
            try
            {
                ApplicationSettings application = SettingsBLL.GetApplicationSettings();

                // Personal preferences of the logged-in account.
                _themePicker.SetSelectedKey(Session.CurrentUser?.ThemeKey);
                SelectLanguage(application.Language);
                SelectTimeFormat(Session.CurrentUser?.TimeFormat);

                if (!CanManageClinic) return;

                string? firstError = null;

                ServiceResult<Clinic> general = await ClinicSettingsBLL.GetGeneralAsync();
                if (general.Success)
                {
                    _general = general.Data;
                    FillGeneral();
                }
                else firstError ??= general.Message;

                ServiceResult<Clinic> location = await ClinicSettingsBLL.GetLocationAsync();
                if (location.Success)
                {
                    _location = location.Data;
                    FillLocation();
                    FillGoogle();
                }
                else firstError ??= location.Message;

                ServiceResult<Clinic> prices = await ClinicSettingsBLL.GetPricesAsync();
                if (prices.Success)
                {
                    _prices = prices.Data;
                    FillPrices();
                }
                else firstError ??= prices.Message;

                ServiceResult<Clinic> doctor = await ClinicSettingsBLL.GetDoctorProfileAsync();
                if (doctor.Success)
                {
                    _doctorProfile = doctor.Data;
                    FillDoctorProfile();
                }
                else firstError ??= doctor.Message;

                ServiceResult<List<ClinicScheduleShift>> schedule = await ClinicSettingsBLL.GetScheduleAsync();
                if (schedule.Success)
                {
                    _schedule.Clear();
                    if (schedule.Data != null) _schedule.AddRange(schedule.Data);

                    // No row means "legacy default 08:00 - 21:45 every day".
                    if (_schedule.Count == 0)
                        _schedule.AddRange(ClinicSettingsBLL.CreateDefaultSchedule());

                    FillSchedule();
                }
                else firstError ??= schedule.Message;

                await LoadLogoAsync();
                await LoadDoctorPhotoAsync();
                await LoadMediaAsync();

                // Printing + backup cards.
                string[] printers = await LoadPrinterNamesAsync();
                FillPrinterCombo(_cmbInvoicePrinter, printers, application.InvoicePrinter);
                FillPrinterCombo(_cmbReceiptPrinter, printers, application.ReceiptPrinter);
                _chkA4.Checked = application.UseA4ForInvoices;

                _chkAutoBackup.Checked = application.AutoBackupOnExit;
                _txtBackupFolder.Text = application.BackupFolder ?? string.Empty;

                if (!string.IsNullOrEmpty(firstError))
                    ShowStatus(firstError!, false);
            }
            finally
            {
                _loading = false;
                if (!IsDisposed && !Disposing)
                    SetEnabledState(true);
            }
        }

        private async Task LoadLogoAsync()
        {
            ServiceResult<ClinicImage> result = await ClinicSettingsBLL.GetLogoAsync();
            if (!result.Success)
            {
                _hasStoredLogo = false;
                SetPicture(_picLogo, null);
                UpdateLogoLabels();
                return;
            }

            _hasStoredLogo = result.Data?.HasImage == true;
            SetPicture(_picLogo, result.Data?.Data);
            UpdateLogoLabels();
        }

        private async Task LoadDoctorPhotoAsync()
        {
            ServiceResult<ClinicImage> result = await ClinicSettingsBLL.GetDoctorPhotoAsync();
            if (!result.Success)
            {
                _hasStoredPhoto = false;
                SetPicture(_picDoctor, null);
                UpdatePhotoLabels();
                return;
            }

            _hasStoredPhoto = result.Data?.HasImage == true;
            SetPicture(_picDoctor, result.Data?.Data);
            UpdatePhotoLabels();
        }

        private async Task LoadMediaAsync()
        {
            ServiceResult<List<ClinicMedia>> list = await ClinicSettingsBLL.GetMediaListAsync();
            if (!list.Success)
            {
                ShowStatus(list.Message, false);
                return;
            }

            _media.Clear();
            if (list.Data != null) _media.AddRange(list.Data);

            for (int index = 0; index < ClinicSettingsBLL.MaxMediaImages; index++)
            {
                SetPicture(_picMedia[index], null);

                ClinicMedia? media = FindMedia(index + 1);
                if (media == null) continue;

                ServiceResult<ClinicMedia> file = await ClinicSettingsBLL.GetMediaFileAsync(media.MediaID);
                if (file.Success && file.Data != null)
                    SetPicture(_picMedia[index], file.Data.FileData);
            }

            UpdateMediaTexts();
        }

        private async Task LoadPrintersAsync()
        {
            string[] printers = await LoadPrinterNamesAsync();
            if (IsDisposed || Disposing) return;

            string invoice = SelectedPrinter(_cmbInvoicePrinter);
            string receipt = SelectedPrinter(_cmbReceiptPrinter);

            FillPrinterCombo(_cmbInvoicePrinter, printers, invoice);
            FillPrinterCombo(_cmbReceiptPrinter, printers, receipt);
        }

        /// <summary>
        /// Reads the installed printers on a background thread: enumerating the
        /// Windows print queue can take a moment and must never freeze the screen.
        /// </summary>
        private static Task<string[]> LoadPrinterNamesAsync()
        {
            return Task.Run(() =>
            {
                try
                {
                    return PrinterSettings.InstalledPrinters
                        .Cast<string>()
                        .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                        .ToArray();
                }
                catch (Exception ex)
                {
                    Logger.Warn("Could not read the installed printers: " + ex.Message);
                    return Array.Empty<string>();
                }
            });
        }

        // ------------------------------------------------------------------
        //  Fill helpers
        // ------------------------------------------------------------------
        private void FillGeneral()
        {
            _txtName.Text = _general?.ClinicName ?? string.Empty;
            _txtPhone.Text = _general?.Phone ?? string.Empty;
            _txtAddress.Text = _general?.Address ?? string.Empty;
        }

        private void FillLocation()
        {
            _txtLocationAddress.Text = _location?.AddressText ?? string.Empty;
            _txtMapsUrl.Text = _location?.GoogleMapsUrl ?? string.Empty;
            _txtLatitude.Text = FormatCoordinate(_location?.Latitude);
            _txtLongitude.Text = FormatCoordinate(_location?.Longitude);
            _txtPlaceId.Text = _location?.GooglePlaceId ?? string.Empty;
        }

        private void FillPrices()
        {
            _numExamPrice.Value = Clamp(_numExamPrice, _prices?.ExamPrice ?? 0m);
            _numFollowUpPrice.Value = Clamp(_numFollowUpPrice, _prices?.FollowUpPrice ?? 0m);
            _numSlotMinutes.Value = Clamp(
                _numSlotMinutes,
                _prices?.SlotMinutes ?? ClinicSettingsBLL.DefaultSlotMinutes);
        }

        private void FillDoctorProfile()
        {
            _txtSpecialty.Text = _doctorProfile?.DoctorSpecialty ?? string.Empty;
            _txtBio.Text = _doctorProfile?.DoctorBio ?? string.Empty;
            _txtExperience.Text = _doctorProfile?.DoctorExperience ?? string.Empty;
        }

        private void FillGoogle()
        {
            _numManualRating.Value = Clamp(_numManualRating, _location?.GoogleRating ?? 0m);
            _numManualReviews.Value = Clamp(_numManualReviews, _location?.GoogleReviewCount ?? 0m);
            UpdateGoogleValues();
        }

        private void FillSchedule()
        {
            for (int day = 0; day < 7; day++)
            {
                ClinicScheduleShift? first = FindShift(day, ClinicScheduleShift.FirstShift);
                ClinicScheduleShift? second = FindShift(day, ClinicScheduleShift.SecondShift);

                _chkDayOff[day].Checked = first == null && second == null;

                if (first != null)
                {
                    SetTime(_dtpShift1From[day], first.OpenTime);
                    SetTime(_dtpShift1To[day], first.CloseTime);
                }

                _chkSecondShift[day].Checked = second != null;

                if (second != null)
                {
                    SetTime(_dtpShift2From[day], second.OpenTime);
                    SetTime(_dtpShift2To[day], second.CloseTime);
                }

                UpdateScheduleRowState(day);
            }
        }

        private void UpdateLogoLabels()
        {
            _lblLogoEmpty.Text = L.T("clinicsettings.noLogo");
            _lblLogoEmpty.Visible = _picLogo.Image == null;
            _btnRemoveLogo.Enabled = _enabled && _hasStoredLogo;
            _btnSaveLogo.Enabled = _enabled;
        }

        private void UpdatePhotoLabels()
        {
            _lblPhotoEmpty.Text = L.T("clinicsettings.noPhoto");
            _lblPhotoEmpty.Visible = _picDoctor.Image == null;
            _btnRemovePhoto.Enabled = _enabled && _hasStoredPhoto;
            _btnSavePhoto.Enabled = _enabled;
        }

        private void UpdateMediaTexts()
        {
            for (int index = 0; index < ClinicSettingsBLL.MaxMediaImages; index++)
            {
                int order = index + 1;
                ClinicMedia? media = FindMedia(order);

                if (media == null)
                {
                    _lblMedia[index].Text = L.T("clinicsettings.mediaEmpty");
                    _btnMediaChoose[index].Text = L.T("clinicsettings.mediaChoose");
                    _btnMediaRemove[index].Visible = false;
                }
                else
                {
                    _lblMedia[index].Text = L.T("clinicsettings.mediaSlot", order);
                    _btnMediaChoose[index].Text = L.T("clinicsettings.mediaReplace");
                    _btnMediaRemove[index].Visible = true;
                }

                _btnMediaChoose[index].Enabled = _enabled;
                _btnMediaRemove[index].Enabled = _enabled;
            }
        }

        private void UpdateGoogleValues()
        {
            _lblGoogleRatingValue.Text = _location?.GoogleRating.HasValue == true
                ? _location.GoogleRating.Value.ToString("0.0", CultureInfo.CurrentCulture) + " / 5"
                : L.T("clinicsettings.googleNone");

            _lblGoogleReviewsValue.Text = _location?.GoogleReviewCount.HasValue == true
                ? _location.GoogleReviewCount.Value.ToString("N0", CultureInfo.CurrentCulture)
                : L.T("clinicsettings.googleNone");

            _lblGoogleSyncValue.Text = _location?.GoogleRatingSyncedAt.HasValue == true
                ? Localization.FormatDateTime(_location.GoogleRatingSyncedAt.Value)
                : L.T("clinicsettings.neverSynced");
        }

        // ------------------------------------------------------------------
        //  Save handlers
        // ------------------------------------------------------------------
        private async void OnSavePersonalClick(object? sender, EventArgs e)
        {
            if (_saving || _loading) return;

            string language = _cmbLanguage.SelectedIndex == 1
                ? Localization.English
                : Localization.Arabic;

            string timeFormat = _cmbTimeFormat.SelectedIndex == 1
                ? UserTimeFormats.TwentyFourHour
                : UserTimeFormats.TwelveHour;

            await RunCardSaveAsync(async () =>
            {
                ServiceResult languageResult = await SettingsBLL.SaveLanguageAsync(language);
                if (!languageResult.Success) return languageResult;

                return await SettingsBLL.SaveTimeFormatAsync(timeFormat);
            }, L.T("settings.personalSaved"));
        }

        private async void OnSaveGeneralClick(object? sender, EventArgs e)
        {
            await RunCardSaveAsync(async () =>
            {
                var clinic = new Clinic
                {
                    ClinicName = _txtName.Text,
                    Phone = _txtPhone.Text,
                    Address = _txtAddress.Text,
                    AddressText = _location?.AddressText,
                    LogoPath = _general?.LogoPath,
                    IsActive = _general?.IsActive ?? true
                };

                ServiceResult<Clinic> result = await ClinicSettingsBLL.SaveGeneralAsync(clinic);
                if (result.Success)
                {
                    _general = result.Data;
                    FillGeneral();
                }
                return result;
            }, L.T("clinicsettings.generalSaved"));
        }

        private async void OnSaveLogoClick(object? sender, EventArgs e)
        {
            if (_pendingLogoBytes == null || _pendingLogoBytes.Length == 0)
            {
                ShowStatus(L.T("clinicsettings.imageRequired"), false);
                return;
            }

            await RunCardSaveAsync(async () =>
            {
                ServiceResult result = await ClinicSettingsBLL.SaveLogoAsync(
                    _pendingLogoBytes, _pendingLogoContentType);

                if (result.Success)
                {
                    _pendingLogoBytes = null;
                    _pendingLogoContentType = null;
                    await LoadLogoAsync();
                }

                return result;
            }, L.T("clinicsettings.logoSaved"));
        }

        private async void OnRemoveLogoClick(object? sender, EventArgs e)
        {
            if (!_hasStoredLogo) return;
            if (!Confirm(L.T("clinicsettings.removeLogoConfirm"))) return;

            await RunCardSaveAsync(async () =>
            {
                ServiceResult result = await ClinicSettingsBLL.ClearLogoAsync();
                if (result.Success)
                {
                    _pendingLogoBytes = null;
                    _pendingLogoContentType = null;
                    _hasStoredLogo = false;
                    SetPicture(_picLogo, null);
                    UpdateLogoLabels();
                }
                return result;
            }, L.T("clinicsettings.logoCleared"));
        }

        private async void OnSaveScheduleClick(object? sender, EventArgs e)
        {
            var rows = new List<ClinicScheduleShift>(14);

            for (int day = 0; day < 7; day++)
            {
                if (_chkDayOff[day].Checked) continue;

                rows.Add(new ClinicScheduleShift
                {
                    DayOfWeek = day,
                    ShiftNumber = ClinicScheduleShift.FirstShift,
                    OpenTime = TimeOf(_dtpShift1From[day]),
                    CloseTime = TimeOf(_dtpShift1To[day])
                });

                if (_chkSecondShift[day].Checked)
                {
                    rows.Add(new ClinicScheduleShift
                    {
                        DayOfWeek = day,
                        ShiftNumber = ClinicScheduleShift.SecondShift,
                        OpenTime = TimeOf(_dtpShift2From[day]),
                        CloseTime = TimeOf(_dtpShift2To[day])
                    });
                }
            }

            if (rows.Count == 0)
            {
                ShowStatus(L.T("clinicsettings.scheduleAllOff"), false);
                return;
            }

            await RunCardSaveAsync(async () =>
            {
                ServiceResult<List<ClinicScheduleShift>> result =
                    await ClinicSettingsBLL.SaveScheduleAsync(rows);

                if (result.Success && result.Data != null)
                {
                    _schedule.Clear();
                    _schedule.AddRange(result.Data);
                    FillSchedule();
                }

                return result;
            }, L.T("clinicsettings.scheduleSaved"));
        }

        private async void OnSaveSlotClick(object? sender, EventArgs e)
        {
            await RunCardSaveAsync(async () =>
            {
                var clinic = new Clinic
                {
                    SlotMinutes = (int)_numSlotMinutes.Value,
                    ExamPrice = _prices?.ExamPrice,
                    FollowUpPrice = _prices?.FollowUpPrice
                };

                ServiceResult<Clinic> result = await ClinicSettingsBLL.SavePricesAsync(clinic);
                if (result.Success)
                {
                    _prices = result.Data;
                    FillPrices();
                }
                return result;
            }, L.T("clinicsettings.pricesSaved"));
        }

        private async void OnSaveDoctorClick(object? sender, EventArgs e)
        {
            await RunCardSaveAsync(async () =>
            {
                var clinic = new Clinic
                {
                    DoctorSpecialty = _txtSpecialty.Text,
                    DoctorBio = _txtBio.Text,
                    DoctorExperience = _txtExperience.Text
                };

                ServiceResult<Clinic> result = await ClinicSettingsBLL.SaveDoctorProfileAsync(clinic);
                if (result.Success)
                {
                    _doctorProfile = result.Data;
                    FillDoctorProfile();
                }
                return result;
            }, L.T("clinicsettings.doctorSaved"));
        }

        private async void OnSavePhotoClick(object? sender, EventArgs e)
        {
            if (_pendingPhotoBytes == null || _pendingPhotoBytes.Length == 0)
            {
                ShowStatus(L.T("clinicsettings.imageRequired"), false);
                return;
            }

            await RunCardSaveAsync(async () =>
            {
                ServiceResult result = await ClinicSettingsBLL.SaveDoctorPhotoAsync(
                    _pendingPhotoBytes, _pendingPhotoContentType);

                if (result.Success)
                {
                    _pendingPhotoBytes = null;
                    _pendingPhotoContentType = null;
                    await LoadDoctorPhotoAsync();
                }

                return result;
            }, L.T("clinicsettings.doctorPhotoSaved"));
        }

        private async void OnRemovePhotoClick(object? sender, EventArgs e)
        {
            if (!_hasStoredPhoto) return;
            if (!Confirm(L.T("clinicsettings.removePhotoConfirm"))) return;

            await RunCardSaveAsync(async () =>
            {
                ServiceResult result = await ClinicSettingsBLL.ClearDoctorPhotoAsync();
                if (result.Success)
                {
                    _pendingPhotoBytes = null;
                    _pendingPhotoContentType = null;
                    _hasStoredPhoto = false;
                    SetPicture(_picDoctor, null);
                    UpdatePhotoLabels();
                }
                return result;
            }, L.T("clinicsettings.doctorPhotoCleared"));
        }

        private async void OnSaveLocationClick(object? sender, EventArgs e)
        {
            ServiceResult<Clinic> built = BuildLocationClinic(
                _location?.GoogleRating, _location?.GoogleReviewCount);
            if (!built.Success || built.Data == null)
            {
                ShowStatus(built.Message, false);
                return;
            }

            await RunCardSaveAsync(async () =>
            {
                ServiceResult<Clinic> result = await ClinicSettingsBLL.SaveLocationAsync(built.Data!);
                if (result.Success)
                {
                    _location = result.Data;
                    FillLocation();
                    FillGoogle();
                }
                return result;
            }, L.T("clinicsettings.locationSaved"));
        }

        private async void OnSavePricesClick(object? sender, EventArgs e)
        {
            await RunCardSaveAsync(async () =>
            {
                var clinic = new Clinic
                {
                    SlotMinutes = _prices?.SlotMinutes ?? (int)_numSlotMinutes.Value,
                    ExamPrice = _numExamPrice.Value > 0m ? _numExamPrice.Value : null,
                    FollowUpPrice = _numFollowUpPrice.Value > 0m ? _numFollowUpPrice.Value : null
                };

                ServiceResult<Clinic> result = await ClinicSettingsBLL.SavePricesAsync(clinic);
                if (result.Success)
                {
                    _prices = result.Data;
                    FillPrices();
                }
                return result;
            }, L.T("clinicsettings.pricesSaved"));
        }

        private async void OnSaveGoogleClick(object? sender, EventArgs e)
        {
            decimal? rating = _numManualRating.Value > 0m ? _numManualRating.Value : null;
            int? reviews = _numManualReviews.Value > 0m ? (int)_numManualReviews.Value : null;

            ServiceResult<Clinic> built = BuildLocationClinic(rating, reviews);
            if (!built.Success || built.Data == null)
            {
                ShowStatus(built.Message, false);
                return;
            }

            await RunCardSaveAsync(async () =>
            {
                ServiceResult<Clinic> result = await ClinicSettingsBLL.SaveLocationAsync(built.Data!);
                if (result.Success)
                {
                    _location = result.Data;
                    FillLocation();
                    FillGoogle();
                }
                return result;
            }, L.T("clinicsettings.googleSaved"));
        }

        private async void OnSavePrintingClick(object? sender, EventArgs e)
        {
            await RunCardSaveAsync(async () =>
            {
                ApplicationSettings application = SettingsBLL.GetApplicationSettings();
                application.InvoicePrinter = SelectedPrinter(_cmbInvoicePrinter);
                application.ReceiptPrinter = SelectedPrinter(_cmbReceiptPrinter);
                application.UseA4ForInvoices = _chkA4.Checked;

                return await SettingsBLL.SaveApplicationAsync(application);
            }, L.T("settings.applicationSaved"));
        }

        private async void OnSaveBackupClick(object? sender, EventArgs e)
        {
            await RunCardSaveAsync(async () =>
            {
                ApplicationSettings application = SettingsBLL.GetApplicationSettings();
                application.AutoBackupOnExit = _chkAutoBackup.Checked;
                application.BackupFolder = _txtBackupFolder.Text;

                return await SettingsBLL.SaveApplicationAsync(application);
            }, L.T("settings.applicationSaved"));
        }

        private async void OnChooseLogoClick(object? sender, EventArgs e)
        {
            byte[]? data = ReadImageFile(out _, out string? detected);
            if (data == null) return;

            _pendingLogoBytes = data;
            _pendingLogoContentType = detected;
            SetPicture(_picLogo, data);
            UpdateLogoLabels();
            ShowStatus(L.T("clinicsettings.imageSelected"), true);
        }

        private async void OnChoosePhotoClick(object? sender, EventArgs e)
        {
            byte[]? data = ReadImageFile(out _, out string? detected);
            if (data == null) return;

            _pendingPhotoBytes = data;
            _pendingPhotoContentType = detected;
            SetPicture(_picDoctor, data);
            UpdatePhotoLabels();
            ShowStatus(L.T("clinicsettings.imageSelected"), true);
        }

        private async Task ChooseMediaAsync(int order)
        {
            if (_saving || _loading) return;

            byte[]? data = ReadImageFile(out string fileName, out string? contentType);
            if (data == null) return;

            ClinicMedia? existing = FindMedia(order);

            await RunCardSaveAsync(async () =>
            {
                ServiceResult result;

                if (existing == null)
                {
                    ServiceResult<ClinicMedia> added = await ClinicSettingsBLL.AddMediaAsync(
                        fileName, data, order);
                    result = added;
                }
                else
                {
                    var media = new ClinicMedia
                    {
                        MediaID = existing.MediaID,
                        SortOrder = order,
                        FileName = fileName,
                        ContentType = contentType ?? string.Empty,
                        FileData = data
                    };

                    ServiceResult<ClinicMedia> updated = await ClinicSettingsBLL.UpdateMediaAsync(media);
                    result = updated;
                }

                if (result.Success)
                    await LoadMediaAsync();

                return result;
            }, L.T("clinicsettings.mediaSaved"));
        }

        private async Task RemoveMediaAsync(int order)
        {
            if (_saving || _loading) return;

            ClinicMedia? existing = FindMedia(order);
            if (existing == null) return;
            if (!Confirm(L.T("clinicsettings.mediaRemoveConfirm"))) return;

            await RunCardSaveAsync(async () =>
            {
                ServiceResult result = await ClinicSettingsBLL.DeleteMediaAsync(existing.MediaID);
                if (result.Success)
                {
                    _media.RemoveAll(m => m.MediaID == existing.MediaID);
                    SetPicture(_picMedia[order - 1], null);
                    await LoadMediaAsync();
                }
                return result;
            }, L.T("clinicsettings.mediaDeleted"));
        }

        private async void OnBrowseFolderClick(object? sender, EventArgs e)
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = L.T("backup.folder"),
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = Directory.Exists(_txtBackupFolder.Text) ? _txtBackupFolder.Text : string.Empty
            };

            if (dialog.ShowDialog(this) == DialogResult.OK)
                _txtBackupFolder.Text = dialog.SelectedPath;

            await Task.CompletedTask;
        }

        /// <summary>
        /// A theme tile was clicked: the theme is applied immediately (all open
        /// controls refresh without a restart) and saved for the logged-in user.
        /// </summary>
        private async void OnThemeSelected(object? sender, EventArgs e)
        {
            if (_loading || IsDisposed || Disposing) return;

            string key = _themePicker.SelectedKey;
            ShowStatus(string.Empty, true);

            UiStyle.SetTheme(key);
            _themePicker.ApplyTheme();

            try
            {
                ServiceResult result = await SettingsBLL.SaveThemeAsync(key);
                if (IsDisposed || Disposing) return;

                ShowStatus(result.Success ? L.T("settings.themeSaved") : result.Message, result.Success);
            }
            catch (Exception ex)
            {
                ShowUnexpectedError(ex);
            }
        }

        /// <summary>
        /// "Generate new recovery key": the current password is asked again and
        /// verified against the stored hash, then a new key is created and shown
        /// once (the previous key stops working immediately).
        /// </summary>
        private async void OnNewRecoveryKeyClick(object? sender, EventArgs e)
        {
            if (_saving || _loading) return;

            if (!RecoveryKeyBLL.CanUseRecoveryKey(Session.Role))
            {
                ShowWarning(L.T("recovery.notAllowed"));
                return;
            }

            string? password;
            using (var prompt = new CurrentPasswordPromptForm())
            {
                if (prompt.ShowDialog(this) != DialogResult.OK) return;
                password = prompt.Password;
            }

            ShowStatus(string.Empty, true);
            _btnNewRecoveryKey.Enabled = false;

            try
            {
                ServiceResult<RecoveryKeyIssue> result =
                    await RecoveryKeyBLL.RegenerateForCurrentUserAsync(password);

                if (IsDisposed || Disposing) return;

                if (!result.Success || result.Data == null)
                {
                    ShowStatus(result.Message, false);
                    return;
                }

                using var keyForm = new RecoveryKeyForm(result.Data.Username, result.Data.RecoveryKey);
                keyForm.ShowDialog(this);

                if (IsDisposed || Disposing) return;
                ShowStatus(L.T("recovery.generated"), true);
            }
            catch (Exception ex)
            {
                ShowUnexpectedError(ex);
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    _btnNewRecoveryKey.Enabled = CanManageClinic &&
                                                 RecoveryKeyBLL.CanUseRecoveryKey(Session.Role);
            }
        }

        // ------------------------------------------------------------------
        //  Save helper
        // ------------------------------------------------------------------
        private async Task RunCardSaveAsync(Func<Task<ServiceResult>> save, string successMessage)
        {
            if (_saving || _loading || save == null) return;

            _saving = true;
            SetEnabledState(false);
            try
            {
                ServiceResult result = await save();
                if (IsDisposed || Disposing) return;

                string message = result.Success
                    ? (string.IsNullOrWhiteSpace(successMessage) ? result.Message : successMessage)
                    : result.Message;

                ShowStatus(message, result.Success);
            }
            catch (Exception ex)
            {
                ShowUnexpectedError(ex);
            }
            finally
            {
                _saving = false;
                if (!IsDisposed && !Disposing)
                    SetEnabledState(true);
            }
        }

        private void ShowStatus(string message, bool success)
        {
            if (IsDisposed || Disposing) return;

            _lblStatus.ForeColor = success ? UiStyle.Success : UiStyle.Danger;
            _lblStatus.Text = message ?? string.Empty;
        }

        // ------------------------------------------------------------------
        //  Enabled state
        // ------------------------------------------------------------------
        private void SetEnabledState(bool enabled)
        {
            _enabled = enabled && !_loading && !_saving;
            bool canManage = CanManageClinic;

            _cmbLanguage.Enabled = _enabled;
            _cmbTimeFormat.Enabled = _enabled;
            _themePicker.Enabled = _enabled;
            _btnSavePersonal.Enabled = _enabled;

            bool clinic = _enabled && canManage;

            _txtName.Enabled = clinic;
            _txtPhone.Enabled = clinic;
            _txtAddress.Enabled = clinic;
            _btnSaveGeneral.Enabled = clinic;

            _btnChooseLogo.Enabled = clinic;
            _btnSaveLogo.Enabled = clinic;
            _btnRemoveLogo.Enabled = clinic && _hasStoredLogo;

            _btnSaveSchedule.Enabled = clinic;

            _numSlotMinutes.Enabled = clinic;
            _btnSaveSlot.Enabled = clinic;

            _txtSpecialty.Enabled = clinic;
            _txtBio.Enabled = clinic;
            _txtExperience.Enabled = clinic;
            _btnSaveDoctor.Enabled = clinic;
            _btnChoosePhoto.Enabled = clinic;
            _btnSavePhoto.Enabled = clinic;
            _btnRemovePhoto.Enabled = clinic && _hasStoredPhoto;

            for (int day = 0; day < 7; day++)
            {
                _chkDayOff[day].Enabled = clinic;
                _chkSecondShift[day].Enabled = clinic;
                UpdateScheduleRowState(day);
            }

            for (int index = 0; index < ClinicSettingsBLL.MaxMediaImages; index++)
            {
                _btnMediaChoose[index].Enabled = clinic;
                _btnMediaRemove[index].Enabled = clinic;
            }

            _txtLocationAddress.Enabled = clinic;
            _txtMapsUrl.Enabled = clinic;
            _txtLatitude.Enabled = clinic;
            _txtLongitude.Enabled = clinic;
            _txtPlaceId.Enabled = clinic;
            _btnSaveLocation.Enabled = clinic;

            _numExamPrice.Enabled = clinic;
            _numFollowUpPrice.Enabled = clinic;
            _btnSavePrices.Enabled = clinic;

            _numManualRating.Enabled = clinic;
            _numManualReviews.Enabled = clinic;
            _btnSaveGoogle.Enabled = clinic;

            _cmbInvoicePrinter.Enabled = clinic;
            _cmbReceiptPrinter.Enabled = clinic;
            _chkA4.Enabled = clinic;
            _btnReloadPrinters.Enabled = clinic;
            _btnSavePrinting.Enabled = clinic;

            _btnNewRecoveryKey.Enabled = clinic &&
                                         RecoveryKeyBLL.CanUseRecoveryKey(Session.Role);

            bool backup = _enabled && Can(Permission.BackupRestore);
            _chkAutoBackup.Enabled = backup;
            _txtBackupFolder.Enabled = backup;
            _btnBrowseFolder.Enabled = backup;
            _btnSaveBackup.Enabled = backup;
        }

        private void UpdateScheduleRowState(int day)
        {
            bool clinic = _enabled && CanManageClinic;
            bool dayOff = _chkDayOff[day].Checked;
            bool second = _chkSecondShift[day].Checked && !dayOff;

            _dtpShift1From[day].Enabled = clinic && !dayOff;
            _dtpShift1To[day].Enabled = clinic && !dayOff;
            _chkSecondShift[day].Enabled = clinic && !dayOff;
            _dtpShift2From[day].Enabled = clinic && second;
            _dtpShift2To[day].Enabled = clinic && second;
        }

        // ------------------------------------------------------------------
        //  Small helpers
        // ------------------------------------------------------------------
        private static string DayKey(int dayOfWeek)
        {
            return "day." + ((DayOfWeek)dayOfWeek).ToString().ToLowerInvariant();
        }

        private static TimeSpan TimeOf(DateTimePicker picker) => picker.Value.TimeOfDay;

        private static void SetTime(DateTimePicker picker, TimeSpan time)
        {
            if (time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
                time = TimeSpan.Zero;

            picker.Value = DateTime.Today.Add(time);
        }

        private static void ApplyTimeFormat(DateTimePicker picker)
        {
            picker.Format = DateTimePickerFormat.Custom;
            picker.CustomFormat = Localization.TimePattern;
        }

        private static decimal Clamp(NumericUpDown input, decimal value)
        {
            if (value < input.Minimum) return input.Minimum;
            if (value > input.Maximum) return input.Maximum;
            return value;
        }

        private static string FormatCoordinate(decimal? value)
        {
            return value.HasValue
                ? value.Value.ToString("0.######", CultureInfo.InvariantCulture)
                : string.Empty;
        }

        private static bool TryParseCoordinate(string? text, out decimal? value)
        {
            value = null;

            if (string.IsNullOrWhiteSpace(text)) return true;

            string trimmed = text!.Trim();

            if (decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal invariant))
            {
                value = invariant;
                return true;
            }

            if (decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out decimal current))
            {
                value = current;
                return true;
            }

            return false;
        }

        /// <summary>Builds the location object from the location card + Google card.</summary>
        private ServiceResult<Clinic> BuildLocationClinic(decimal? rating, int? reviewCount)
        {
            if (!TryParseCoordinate(_txtLatitude.Text, out decimal? latitude))
                return ServiceResult<Clinic>.ErrorKey("validation.invalidNumber");

            if (!TryParseCoordinate(_txtLongitude.Text, out decimal? longitude))
                return ServiceResult<Clinic>.ErrorKey("validation.invalidNumber");

            return ServiceResult<Clinic>.FromData(new Clinic
            {
                AddressText = _txtLocationAddress.Text,
                GoogleMapsUrl = _txtMapsUrl.Text,
                Latitude = latitude,
                Longitude = longitude,
                GooglePlaceId = _txtPlaceId.Text,
                GoogleRating = rating,
                GoogleReviewCount = reviewCount,
                GoogleRatingSyncedAt = _location?.GoogleRatingSyncedAt
            });
        }

        private ClinicMedia? FindMedia(int sortOrder)
        {
            foreach (ClinicMedia media in _media)
            {
                if (media.SortOrder == sortOrder) return media;
            }
            return null;
        }

        private ClinicScheduleShift? FindShift(int dayOfWeek, int shiftNumber)
        {
            foreach (ClinicScheduleShift shift in _schedule)
            {
                if (shift.DayOfWeek == dayOfWeek && shift.ShiftNumber == shiftNumber)
                    return shift;
            }
            return null;
        }

        private byte[]? ReadImageFile(out string fileName, out string? contentType)
        {
            fileName = string.Empty;
            contentType = null;

            using var dialog = new OpenFileDialog
            {
                Title = L.T("clinicsettings.chooseImage"),
                Filter = L.T("common.jpgPngFilter"),
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return null;

            try
            {
                var info = new FileInfo(dialog.FileName);

                if (info.Length > ClinicSettingsBLL.MaxImageSizeBytes)
                {
                    ShowStatus(L.T("clinicsettings.imageTooLarge"), false);
                    return null;
                }

                byte[] data = File.ReadAllBytes(dialog.FileName);

                ServiceResult validation = ClinicSettingsBLL.ValidateImage(data, null, out string? detected);
                if (!validation.Success)
                {
                    ShowStatus(validation.Message, false);
                    return null;
                }

                fileName = info.Name;
                contentType = detected;
                return data;
            }
            catch (Exception ex)
            {
                Logger.Error("Could not read the selected image file.", ex);
                ShowStatus(L.T("msg.error"), false);
                return null;
            }
        }

        /// <summary>Shows image bytes in a preview box (null clears it).</summary>
        private static void SetPicture(PictureBox box, byte[]? data)
        {
            if (box == null) return;

            Image? old = box.Image;
            box.Image = null;
            old?.Dispose();

            if (data == null || data.Length == 0) return;

            try
            {
                using var stream = new MemoryStream(data);
                using var image = Image.FromStream(stream);
                box.Image = new Bitmap(image);
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not preview an image: " + ex.Message);
            }
        }

        private void SelectLanguage(string? language)
        {
            _cmbLanguage.SelectedIndex =
                Localization.NormalizeLanguage(language) == Localization.English ? 1 : 0;
        }

        private void SelectTimeFormat(string? timeFormat)
        {
            _cmbTimeFormat.SelectedIndex =
                Localization.NormalizeTimeFormat(timeFormat) == Localization.TwentyFourHourFormat
                    ? 1
                    : 0;
        }

        private static string SelectedPrinter(ComboBox combo)
        {
            if (combo.SelectedIndex <= 0) return string.Empty;
            return combo.SelectedItem as string ?? string.Empty;
        }

        private static void FillPrinterCombo(ComboBox combo, IReadOnlyList<string> printers, string? selected)
        {
            combo.BeginUpdate();
            try
            {
                combo.Items.Clear();
                combo.Items.Add(L.T("settings.systemDefaultPrinter"));

                foreach (string printer in printers)
                    combo.Items.Add(printer);

                // Keep a saved printer that is not installed anymore selectable.
                if (!string.IsNullOrWhiteSpace(selected) && !combo.Items.Contains(selected))
                    combo.Items.Add(selected);

                combo.SelectedIndex = string.IsNullOrWhiteSpace(selected)
                    ? 0
                    : Math.Max(0, combo.Items.IndexOf(selected));
            }
            finally
            {
                combo.EndUpdate();
            }
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("settings.title");
            _lblNoClinic.Text = L.T("settings.noClinic");

            foreach ((string key, Action<string> apply) in _localized)
            {
                apply(L.T(key));
            }

            _themePicker.ApplyLanguage();

            // Language / time-format entries keep their selection.
            int languageIndex = _cmbLanguage.SelectedIndex;
            if (_cmbLanguage.Items.Count >= 2)
            {
                _cmbLanguage.Items[0] = L.T("common.arabic");
                _cmbLanguage.Items[1] = L.T("common.english");
                _cmbLanguage.SelectedIndex = languageIndex < 0 ? 0 : languageIndex;
            }

            int timeFormatIndex = _cmbTimeFormat.SelectedIndex;
            if (_cmbTimeFormat.Items.Count >= 2)
            {
                _cmbTimeFormat.Items[0] = L.T("settings.timeFormat12");
                _cmbTimeFormat.Items[1] = L.T("settings.timeFormat24");
                _cmbTimeFormat.SelectedIndex = timeFormatIndex < 0 ? 0 : timeFormatIndex;
            }

            RelabelDefaultPrinterItem(_cmbInvoicePrinter, SelectedPrinter(_cmbInvoicePrinter));
            RelabelDefaultPrinterItem(_cmbReceiptPrinter, SelectedPrinter(_cmbReceiptPrinter));

            for (int day = 0; day < 7; day++)
            {
                ApplyTimeFormat(_dtpShift1From[day]);
                ApplyTimeFormat(_dtpShift1To[day]);
                ApplyTimeFormat(_dtpShift2From[day]);
                ApplyTimeFormat(_dtpShift2To[day]);
            }

            UpdateLogoLabels();
            UpdatePhotoLabels();
            UpdateMediaTexts();
            UpdateGoogleValues();

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            _lblNoClinic.TextAlign = alignment;
            _lblStatus.TextAlign = alignment;
            _lblLogoEmpty.TextAlign = alignment;
            _lblPhotoEmpty.TextAlign = alignment;
            _lblGoogleRatingValue.TextAlign = alignment;
            _lblGoogleReviewsValue.TextAlign = alignment;
            _lblGoogleSyncValue.TextAlign = alignment;

            ApplyCardVisibility();
        }

        private static void RelabelDefaultPrinterItem(ComboBox combo, string selected)
        {
            if (combo.Items.Count == 0)
            {
                combo.Items.Add(L.T("settings.systemDefaultPrinter"));
                return;
            }

            combo.Items[0] = L.T("settings.systemDefaultPrinter");
            combo.SelectedIndex = string.IsNullOrWhiteSpace(selected)
                ? 0
                : Math.Max(0, combo.Items.IndexOf(selected));
        }
    }
}
