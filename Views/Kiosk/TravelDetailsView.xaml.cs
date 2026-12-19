using System;
using System.Windows;
using System.Windows.Controls;
using PakClear.ViewModels;

namespace PakClear.Views.Kiosk
{
    /// <summary>
    /// Interaction logic for TravelDetailsView.xaml (Screen 3: Confirm Your Travel Details).
    /// </summary>
    public partial class TravelDetailsView : UserControl
    {
        private string _languageCode = "EN";

        /// <summary>
        /// Raised when the passenger taps Rescan Passport to return to ScanPassportView.
        /// </summary>
        public event EventHandler? RescanRequested;

        /// <summary>
        /// Raised when the passenger taps Confirm Details to proceed to Capture Face.
        /// </summary>
        public event EventHandler? ConfirmRequested;

        public TravelDetailsView() : this("EN", null)
        {
        }

        public TravelDetailsView(string languageCode, KioskViewModel? session)
        {
            InitializeComponent();
            ApplyLanguage(languageCode);
            LoadTravelDetails(session);
        }

        private static readonly System.Collections.Generic.Dictionary<string, string> Cities = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ISB"] = "Islamabad", ["LHE"] = "Lahore", ["KHI"] = "Karachi", ["PEW"] = "Peshawar",
            ["LHR"] = "London", ["DXB"] = "Dubai", ["DOH"] = "Doha", ["JED"] = "Jeddah",
            ["AUH"] = "Abu Dhabi", ["IST"] = "Istanbul", ["JFK"] = "New York", ["YYZ"] = "Toronto"
        };

        private static string City(string code) => Cities.TryGetValue(code, out var name) ? name : code;

        private void LoadTravelDetails(KioskViewModel? vm)
        {
            if (vm == null) return;

            string dash = "—";
            string Or(string v) => string.IsNullOrWhiteSpace(v) ? dash : v;

            TxtPassengerName.Text = Or(vm.PassengerName);
            TxtPassportNumber.Text = Or(vm.PassportNumber);
            bool isPak = vm.Nationality.Contains("PAK", StringComparison.OrdinalIgnoreCase);
            TxtNationality.Text = isPak
                ? (_languageCode == "UR" ? "پاکستانی (PAK)" : "Pakistani (PAK)")
                : Or(vm.Nationality);
            TxtDateOfBirth.Text = Or(vm.DateOfBirth);

            TxtFlightNumber.Text = Or(vm.FlightNumber);
            bool hasRoute = !string.IsNullOrWhiteSpace(vm.OriginAirport) && vm.OriginAirport != "-";
            TxtFlightRoute.Text = hasRoute ? $"{vm.OriginAirport} → {vm.DestinationAirport}" : dash;
            TxtFlightCity.Text = hasRoute ? $"{City(vm.OriginAirport)} to {City(vm.DestinationAirport)}" : string.Empty;
            TxtSeatNumber.Text = Or(vm.SeatNumber);
            TxtSeatType.Text = string.Empty;
            TxtGateNumber.Text = Or(vm.GateAssigned);
            TxtBoardingTime.Text = Or(vm.DepartureTimeText);
        }

        public void ApplyLanguage(string languageCode)
        {
            _languageCode = languageCode;

            if (languageCode == "UR")
            {
                MainContentGrid.FlowDirection = FlowDirection.RightToLeft;
                TxtStep1Label.Text = "پاسپورٹ اسکین";
                TxtStep2Label.Text = "سفری تفصیلات";
                TxtStep3Label.Text = "چہرے کی تصدیق";
                TxtStepBadge.Text = "مرحلہ 2 از 3  •  مسافر اور پرواز کی تصدیق";
                TxtHeading.Text = "اپنی سفری تفصیلات کی تصدیق کریں";
                TxtInstructions.Text = "براہ کرم چہرے کی تصدیق کے مرحلے پر جانے سے پہلے نیچے دی گئی اپنی پاسپورٹ اور پرواز کی تفصیلات کا جائزہ لیں۔";
                TxtChipVerified.Text = "پاسپورٹ ڈیٹا لوڈ ہو گیا";

                TxtIdentityHeader.Text = "مسافر کی شناخت";
                TxtNameLabel.Text = "مسافر کا نام";
                TxtPassportLabel.Text = "پاسپورٹ نمبر";
                TxtNationalityLabel.Text = "قومیت";
                TxtDobLabel.Text = "تاریخ پیدائش";

                TxtFlightHeader.Text = "پرواز اور بورڈنگ";
                TxtFlightLabel.Text = "فلائٹ نمبر";
                TxtSeatLabel.Text = "سیٹ نمبر";
                TxtGateLabel.Text = "گیٹ نمبر";

                TxtBottomNote.Text = "اگر کوئی تفصیل غلط ہو تو پاسپورٹ دوبارہ اسکین کرنے کے لیے دبائیں۔";
                TxtRescanButton.Text = "پاسپورٹ دوبارہ اسکین کریں";
                TxtConfirmButton.Text = "تفصیلات کی تصدیق کریں";
            }
            else
            {
                MainContentGrid.FlowDirection = FlowDirection.LeftToRight;
                TxtStep1Label.Text = "Scan Passport";
                TxtStep2Label.Text = "Travel Details";
                TxtStep3Label.Text = "Face Verification";
                TxtStepBadge.Text = "STEP 2 OF 3  •  PASSENGER & FLIGHT VERIFICATION";
                TxtHeading.Text = "Confirm Your Travel Details";
                TxtInstructions.Text = "Please review your extracted passport and boarding information below before proceeding to facial verification.";
                TxtChipVerified.Text = "PASSPORT DATA LOADED";

                TxtIdentityHeader.Text = "PASSENGER IDENTITY";
                TxtNameLabel.Text = "Passenger Name";
                TxtPassportLabel.Text = "Passport Number";
                TxtNationalityLabel.Text = "Nationality";
                TxtDobLabel.Text = "Date of Birth";

                TxtFlightHeader.Text = "FLIGHT & BOARDING";
                TxtFlightLabel.Text = "Flight Number";
                TxtSeatLabel.Text = "Seat Number";
                TxtGateLabel.Text = "Gate Number";

                TxtBottomNote.Text = "If any detail looks incorrect, tap Rescan Passport to read your document again.";
                TxtRescanButton.Text = "Rescan Passport";
                TxtConfirmButton.Text = "Confirm Details";
            }
        }

        private void BtnRescanPassport_Click(object sender, RoutedEventArgs e)
        {
            RescanRequested?.Invoke(this, EventArgs.Empty);
        }

        private void BtnConfirmDetails_Click(object sender, RoutedEventArgs e)
        {
            ConfirmRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}