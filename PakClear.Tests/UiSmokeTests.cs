using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PakClear.ViewModels;
using PakClear.Views;
using PakClear.Views.Kiosk;

namespace PakClear.Tests;

[Trait("Category", "UI")]
public class UiSmokeTests
{
    private static readonly Uri ThemeDictionaryUri =
        new("pack://application:,,,/PakClear;component/Resources/Styles/Theme.xaml", UriKind.Absolute);

    private static bool _resourcesLoaded;

    private static void EnsureApplicationResourcesLoaded()
    {
        if (Application.Current == null)
        {
            _ = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };
        }

        if (!_resourcesLoaded)
        {
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = ThemeDictionaryUri
            });
            _resourcesLoaded = true;
        }
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            try
            {
                EnsureApplicationResourcesLoaded();
                action();
                PumpDispatcher(dispatcher);
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                dispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
        }
    }

    private static void PumpDispatcher(Dispatcher dispatcher)
    {
        var frame = new DispatcherFrame();
        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void SmokeTestWindow(Func<Window> factory)
    {
        RunOnStaThread(() =>
        {
            Window? window = null;
            try
            {
                window = factory();
                window.Show();
                PumpDispatcher(Dispatcher.CurrentDispatcher);

                Assert.False(string.IsNullOrWhiteSpace(window.Title), $"Window {window.GetType().Name} has an empty Title.");

                WindowFit.ToWorkArea(window);
                Rect workArea = SystemParameters.WorkArea;

                // Ensure the window rectangle fits within WorkArea (allow 1px rounding tolerance).
                Assert.True(window.Left >= workArea.Left - 1, $"{window.GetType().Name} Left ({window.Left}) < WorkArea.Left ({workArea.Left})");
                Assert.True(window.Top >= workArea.Top - 1, $"{window.GetType().Name} Top ({window.Top}) < WorkArea.Top ({workArea.Top})");
                Assert.True(window.Left + window.Width <= workArea.Right + 1, $"{window.GetType().Name} Right ({window.Left + window.Width}) > WorkArea.Right ({workArea.Right})");
                Assert.True(window.Top + window.Height <= workArea.Bottom + 1, $"{window.GetType().Name} Bottom ({window.Top + window.Height}) > WorkArea.Bottom ({workArea.Bottom})");
            }
            finally
            {
                window?.Close();
            }
        });
    }

    [Fact]
    public void LauncherWindow_OpensFitsAndCloses()
        => SmokeTestWindow(() => new LauncherWindow());

    [Fact]
    public void KioskShellWindow_OpensFitsAndCloses()
        => SmokeTestWindow(() => new KioskShellWindow());

    [Fact]
    public void ManifestManagementWindow_OpensFitsAndCloses()
        => SmokeTestWindow(() => new ManifestManagementWindow());

    [Fact]
    public void GateDashboardWindow_OpensFitsAndCloses()
        => SmokeTestWindow(() => new GateDashboardWindow());

    [Fact]
    public void OfficerConsoleWindow_OpensFitsAndCloses()
        => SmokeTestWindow(() => new OfficerConsoleWindow());

    [Theory]
    [InlineData("EN")]
    [InlineData("UR")]
    public void KioskViews_InstantiateWithoutError_InEnglishAndUrdu(string languageCode)
    {
        RunOnStaThread(() =>
        {
            var views = new UserControl[]
            {
                new ScanPassportView(),
                new ScanErrorView(languageCode, "Test error", 1),
                new TravelDetailsView(languageCode, new KioskViewModel()),
                new CaptureFaceView(),
                new VerifyingView(),
                new ClearedView(),
                new FlaggedHoldView()
            };

            foreach (var view in views)
            {
                var method = view.GetType().GetMethod("ApplyLanguage", new[] { typeof(string) });
                if (method != null)
                {
                    method.Invoke(view, new object[] { languageCode });
                }
                Assert.NotNull(view.Content);
            }
        });
    }

    [Fact]
    public void TravelDetailsView_DisplaysPassengerDataFromKioskViewModel()
    {
        RunOnStaThread(() =>
        {
            var vm = new KioskViewModel
            {
                PassengerName = "Ayesha Test Passenger",
                PassportNumber = "TST123456",
                Nationality = "PAK",
                DateOfBirth = "1992-05-14",
                FlightNumber = "PK 785",
                OriginAirport = "ISB",
                DestinationAirport = "LHR",
                SeatNumber = "14A",
                GateAssigned = "Gate A1",
                DepartureTimeText = "18:30"
            };

            var view = new TravelDetailsView("EN", vm);

            Assert.Equal("Ayesha Test Passenger", ((TextBlock)view.FindName("TxtPassengerName")).Text);
            Assert.Equal("TST123456", ((TextBlock)view.FindName("TxtPassportNumber")).Text);
            Assert.Contains("PAK", ((TextBlock)view.FindName("TxtNationality")).Text);
            Assert.Equal("1992-05-14", ((TextBlock)view.FindName("TxtDateOfBirth")).Text);
            Assert.Equal("PK 785", ((TextBlock)view.FindName("TxtFlightNumber")).Text);
            Assert.Contains("ISB", ((TextBlock)view.FindName("TxtFlightRoute")).Text);
            Assert.Contains("LHR", ((TextBlock)view.FindName("TxtFlightRoute")).Text);
            Assert.Equal("14A", ((TextBlock)view.FindName("TxtSeatNumber")).Text);
            Assert.Equal("Gate A1", ((TextBlock)view.FindName("TxtGateNumber")).Text);
            Assert.Equal("18:30", ((TextBlock)view.FindName("TxtBoardingTime")).Text);
        });
    }
}
