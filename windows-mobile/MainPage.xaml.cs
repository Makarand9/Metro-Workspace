using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using MetroWorkspaceW10M.Models;
using MetroWorkspaceW10M.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.Networking.Connectivity;
using Windows.System;
using Windows.Graphics.Display;
using Windows.Foundation.Metadata;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Core;
using Windows.UI.Popups;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace MetroWorkspaceW10M
{
    public sealed partial class MainPage : Page
    {
        private readonly StorageService _storage = new StorageService();
        private readonly GoogleWorkspaceService _google = new GoogleWorkspaceService();
        private readonly MicrosoftGraphService _msGraph = new MicrosoftGraphService();
        private readonly ImapPopSmtpService _imap = new ImapPopSmtpService();

        private MetroPalette _palette;
        private string _selectedAccountId = "ALL";
        private string _selectedFolder = "INBOX";
        private MailMessageItem _currentMessage;
        private string _mailQuickFilter = "ALL";
        private bool _mailGroupThreads = false;
        private bool _mailSelectMode = false;
        private readonly HashSet<string> _selectedMailKeys = new HashSet<string>();
        private List<MailMessageItem> _lastFilteredMail = new List<MailMessageItem>();
        private bool _readerAllowRemoteImages = true;
        private bool _readerLightSheet = true;
        private string _currentUnsubscribeTarget = string.Empty;
        private string _currentBrowserUrl = string.Empty;
        private EmailAttachmentItem _currentImageViewerAtt;
        private byte[] _currentImageViewerBytes;
        private readonly List<EmailAttachmentItem> _composeAttachments = new List<EmailAttachmentItem>();
        private bool _readerHtmlMode = false;
        private string _pendingMsDeviceCode = string.Empty;
        private DispatcherTimer _autoSyncTimer;
        private readonly List<string> _diagLog = new List<string>();

        // Drive navigation stack (Google Drive & OneDrive)
        private readonly Stack<string> _driveFolderIds = new Stack<string>();
        private readonly Stack<string> _driveFolderNames = new Stack<string>();
        private string _currentDriveFolderId = string.Empty;
        private string _currentDrivePath = "DRIVE / ALL FILES";
        private string _driveFilterMode = "ALL";
        private string _lastDriveError = string.Empty;
        private bool _calShowAllTime = false;
        private bool _hideDoneTasks = false;
        private bool _isSyncing = false;
        private bool _isInitialized = false;
        private bool _isPopulatingSettings = false;
        private bool _dirtyMail = true;
        private bool _dirtyPeople = true;
        private bool _dirtyCal = true;
        private bool _dirtyTasks = true;
        private bool _dirtyDrive = true;
        private bool _dirtyNotes = true;
        private int _mailRenderLimit = 50;
        private int _peopleRenderLimit = 60;
        private int _calRenderLimit = 60;
        private int _tasksRenderLimit = 60;
        private int _driveRenderLimit = 50;
        private int _notesRenderLimit = 50;

        private static readonly string[] Folders = new string[] { "INBOX", "SENT", "STARRED", "DRAFTS", "TRASH", "ALL" };

        public MainPage()
        {
            this.InitializeComponent();
            ReaderWebView.ScriptNotify += ReaderWebView_ScriptNotify;
            if (Windows.Foundation.Metadata.ApiInformation.IsEventPresent("Windows.UI.Xaml.Controls.WebView", "NewWindowRequested"))
            {
                ReaderWebView.NewWindowRequested += ReaderWebView_NewWindowRequested;
                InAppBrowserWebView.NewWindowRequested += InAppBrowserWebView_NewWindowRequested;
            }
            this.Loaded += MainPage_Loaded;
            SystemNavigationManager.GetForCurrentView().BackRequested += MainPage_BackRequested;
        }

        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isInitialized) return;
            _isInitialized = true;
            await _storage.LoadAsync();
            if (string.IsNullOrWhiteSpace(_storage.Data.Settings.AccentHex) || _storage.Data.Settings.AccentHex == "#0078D7")
            {
                _storage.Data.Settings.AccentHex = "#00ABA9";
            }
            Log("[INIT] Metro Workspace v0.0.12.4 (Zero-Wipe Atomic Storage + Lazy UI + Parallel Hub Sync) ready.");
            ApplyTheme();
            PopulateSettingsUi();
            RebuildAccountFilters();
            RebuildFolderStrip();
            RebuildDriveFilterStrip();
            RenderAllHubs();
            SetupAutoRefreshTimer();
            await UpdateCacheSizeDisplayAsync();

            if (_storage.Data.Accounts.Count > 0)
            {
                if (IsInternetAvailable())
                {
                    await SyncAllAsync(false);
                }
                else
                {
                    ShowStatus("Offline — showing cached workspace data.", false);
                }
            }
        }

        private void MainPage_BackRequested(object sender, BackRequestedEventArgs e)
        {
            if (ImageViewerOverlay.Visibility == Visibility.Visible)
            {
                CloseImageViewer();
                e.Handled = true;
            }
            else if (InAppBrowserOverlay.Visibility == Visibility.Visible)
            {
                if (InAppBrowserWebView.CanGoBack)
                {
                    InAppBrowserWebView.GoBack();
                }
                else
                {
                    CloseInAppBrowser();
                }
                e.Handled = true;
            }
            else if (AccountOverlay.Visibility == Visibility.Visible)
            {
                AccountOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
            else if (ComposeOverlay.Visibility == Visibility.Visible)
            {
                ComposeOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
            else if (ReaderOverlay.Visibility == Visibility.Visible)
            {
                ReaderOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
            else if (NoteReaderOverlay.Visibility == Visibility.Visible)
            {
                NoteReaderOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
            else if (MainPivot.SelectedIndex != 0)
            {
                MainPivot.SelectedIndex = 0;
                e.Handled = true;
            }
        }

        private void Log(string msg)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg;
            _diagLog.Insert(0, line);
            if (_diagLog.Count > 60) _diagLog.RemoveAt(_diagLog.Count - 1);
            if (DiagLogText != null)
            {
                DiagLogText.Text = string.Join("\n", _diagLog);
            }
        }

        private void ShowStatus(string text, bool isBusy)
        {
            BusyBar.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
            if (string.IsNullOrWhiteSpace(text))
            {
                StatusBanner.Visibility = Visibility.Collapsed;
            }
            else
            {
                StatusBannerText.Text = text;
                StatusBanner.Visibility = Visibility.Visible;
            }

            if (AccountBusyBar != null && AccountStatusBanner != null && AccountStatusText != null)
            {
                if (AccountOverlay != null && AccountOverlay.Visibility == Visibility.Visible)
                {
                    AccountBusyBar.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        AccountStatusBanner.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        AccountStatusText.Text = text;
                        AccountStatusBanner.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    AccountBusyBar.Visibility = Visibility.Collapsed;
                    AccountStatusBanner.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void AttachSwipeGesture(FrameworkElement row, Action onSwipeRight, Action onSwipeLeft)
        {
            if (row == null) return;
            TranslateTransform tt = new TranslateTransform();
            row.RenderTransform = tt;
            row.ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateRailsX | ManipulationModes.System;
            row.ManipulationDelta += delegate (object sender, ManipulationDeltaRoutedEventArgs e)
            {
                double x = e.Cumulative.Translation.X;
                double y = e.Cumulative.Translation.Y;
                if (Math.Abs(x) > Math.Abs(y) && Math.Abs(x) > 12)
                {
                    if (x > 120) x = 120;
                    if (x < -120) x = -120;
                    tt.X = x;
                }
            };
            row.ManipulationCompleted += delegate (object sender, ManipulationCompletedRoutedEventArgs e)
            {
                double dx = tt.X;
                tt.X = 0;
                if (dx > 65 && onSwipeRight != null)
                {
                    onSwipeRight();
                }
                else if (dx < -65 && onSwipeLeft != null)
                {
                    onSwipeLeft();
                }
            };
        }

        private void CopyTextToClipboard(string text, string statusMsg)
        {
            try
            {
                DataPackage dp = new DataPackage();
                dp.SetText(text ?? string.Empty);
                Clipboard.SetContent(dp);
                ShowStatus(statusMsg, false);
            }
            catch (Exception ex)
            {
                ShowStatus("Clipboard error: " + ex.Message, false);
            }
        }

        private void SyncStatusBarTheme()
        {
            try
            {
                if (ApiInformation.IsTypePresent("Windows.UI.ViewManagement.StatusBar") && _palette != null)
                {
                    Type sbType = Type.GetType("Windows.UI.ViewManagement.StatusBar, Windows, ContentType=WindowsRuntime");
                    if (sbType == null) return;
                    MethodInfo getView = sbType.GetRuntimeMethod("GetForCurrentView", new Type[0]);
                    if (getView == null) return;
                    object sb = getView.Invoke(null, null);
                    if (sb == null) return;
                    PropertyInfo bgProp = sbType.GetRuntimeProperty("BackgroundColor");
                    PropertyInfo opProp = sbType.GetRuntimeProperty("BackgroundOpacity");
                    PropertyInfo fgProp = sbType.GetRuntimeProperty("ForegroundColor");
                    if (bgProp != null) bgProp.SetValue(sb, _palette.IsLight ? Colors.White : Colors.Black);
                    if (opProp != null) opProp.SetValue(sb, 1.0);
                    if (fgProp != null) fgProp.SetValue(sb, _palette.IsLight ? Colors.Black : Colors.White);
                }
            }
            catch { }
        }

        private void ApplyTheme()
        {
            SyncStatusBarTheme();
            WorkspaceSettings s = _storage.Data.Settings;
            _palette = ThemeService.GetPalette(s.Theme, s.AccentHex);
            this.RequestedTheme = _palette.IsLight ? ElementTheme.Light : ElementTheme.Dark;
            this.Background = _palette.BackgroundBrush;
            RootGrid.Background = _palette.BackgroundBrush;
            HeaderTitle.Foreground = _palette.TextPrimaryBrush;
            HeaderTelemetry.Foreground = _palette.AccentBrush;
            EyebrowAccentDot.Background = _palette.AccentBrush;
            BusyBar.Foreground = _palette.AccentBrush;
            StatusBanner.Background = _palette.SurfaceBrush;
            StatusBanner.BorderBrush = _palette.AccentBrush;
            StatusBannerText.Foreground = _palette.TextPrimaryBrush;
            MetroAppBar.Background = _palette.SurfaceBrush;
            MetroAppBar.BorderBrush = _palette.BorderBrush;
            WideStatusTile.Background = _palette.SurfaceBrush;
            WideStatusTile.BorderBrush = _palette.AccentBrush;
            HubStatusHeadline.Foreground = _palette.TextPrimaryBrush;
            HubStatusSub.Foreground = _palette.TextSecondaryBrush;
            TileMailBtn.Background = _palette.AccentBrush;
            HubComposeBtn.Background = _palette.AccentBrush;
            AddAccountBtn.Background = _palette.AccentBrush;
            SavePrefsBtn.Background = _palette.AccentBrush;
            ReaderOverlay.Background = _palette.BackgroundBrush;
            ComposeOverlay.Background = _palette.BackgroundBrush;
            AccountOverlay.Background = _palette.BackgroundBrush;
            NoteReaderOverlay.Background = _palette.BackgroundBrush;
        }

        private void SetupAutoRefreshTimer()
        {
            if (_autoSyncTimer != null)
            {
                _autoSyncTimer.Stop();
                _autoSyncTimer = null;
            }
            int mins = _storage.Data.Settings.AutoRefreshMinutes;
            if (mins > 0)
            {
                _autoSyncTimer = new DispatcherTimer();
                _autoSyncTimer.Interval = TimeSpan.FromMinutes(mins);
                _autoSyncTimer.Tick += async delegate { await SyncAllAsync(false); };
                _autoSyncTimer.Start();
            }
        }

        private void MainPivot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_palette == null) return;
            int idx = MainPivot.SelectedIndex;
            if (idx == 1 && _dirtyMail) { _dirtyMail = false; RenderMailList(); }
            else if (idx == 2 && _dirtyPeople) { _dirtyPeople = false; RenderPeopleList(); }
            else if (idx == 3 && _dirtyCal) { _dirtyCal = false; RenderCalendarList(); }
            else if (idx == 4 && _dirtyTasks) { _dirtyTasks = false; RenderTasksList(); }
            else if (idx == 5 && _dirtyDrive) { _dirtyDrive = false; RenderDriveList(); }
            else if (idx == 6 && _dirtyNotes) { _dirtyNotes = false; RenderNotesList(); }
            else if (idx == 7)
            {
                PopulateSettingsUi();
            }
        }

        private void TileMailBtn_Click(object sender, RoutedEventArgs e) { MainPivot.SelectedIndex = 1; }
        private void TilePeopleBtn_Click(object sender, RoutedEventArgs e) { MainPivot.SelectedIndex = 2; }
        private void TileCalBtn_Click(object sender, RoutedEventArgs e) { MainPivot.SelectedIndex = 3; }
        private void TileTasksBtn_Click(object sender, RoutedEventArgs e) { MainPivot.SelectedIndex = 4; }
        private void TileFilesBtn_Click(object sender, RoutedEventArgs e) { MainPivot.SelectedIndex = 5; }
        private void TileNotesBtn_Click(object sender, RoutedEventArgs e) { MainPivot.SelectedIndex = 6; }
        private void HubOAuthBtn_Click(object sender, RoutedEventArgs e) { PopulateSettingsUi(); MainPivot.SelectedIndex = 7; }

        private void SearchToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            MainPivot.SelectedIndex = 1;
            MailSearchBar.Visibility = (MailSearchBar.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void SyncNowBtn_Click(object sender, RoutedEventArgs e)
        {
            await SyncAllAsync(true);
        }

        private async void MailSyncBtn_Click(object sender, RoutedEventArgs e)
        {
            await SyncSingleHubAsync("MAIL", MailSearchBox.Text);
        }

        private async void PeopleSyncBtn_Click(object sender, RoutedEventArgs e)
        {
            await SyncSingleHubAsync("PEOPLE");
        }

        private async void CalSyncBtn_Click(object sender, RoutedEventArgs e)
        {
            await SyncSingleHubAsync("CALENDAR");
        }

        private async void TasksSyncBtn_Click(object sender, RoutedEventArgs e)
        {
            await SyncSingleHubAsync("TASKS");
        }

        private async void NotesSyncBtn_Click(object sender, RoutedEventArgs e)
        {
            await SyncSingleHubAsync("NOTES");
        }

        private async void MailSearchGoBtn_Click(object sender, RoutedEventArgs e)
        {
            await SyncSingleHubAsync("MAIL", MailSearchBox.Text);
        }

        private async Task SyncSingleHubAsync(string hub, string searchQuery = "")
        {
            if (_storage.Data.Accounts.Count == 0)
            {
                ShowStatus("No accounts linked yet. Tap ACCOUNT at bottom right or swipe to settings.", false);
                return;
            }
            if (!IsInternetAvailable())
            {
                ShowStatus("Offline — showing cached " + hub.ToLowerInvariant() + " data.", false);
                return;
            }
            if (_isSyncing)
            {
                ShowStatus("Sync already in progress...", true);
                return;
            }
            _isSyncing = true;
            try
            {
                ShowStatus("Syncing " + hub + "...", true);
                WorkspaceSettings s = _storage.Data.Settings;
                int maxM = s.DefaultMaxMessages <= 0 ? 50 : s.DefaultMaxMessages;
                int errors = 0;

                if (hub == "MAIL")
                {
                    List<MailMessageItem> freshMsgs = new List<MailMessageItem>();
                    for (int i = 0; i < _storage.Data.Accounts.Count; i++)
                    {
                        AccountConfig acc = _storage.Data.Accounts[i];
                        if (!acc.Enabled || !acc.SyncEmail) continue;
                        try
                        {
                            if (acc.Provider == "GoogleOAuth")
                                freshMsgs.AddRange(await _google.FetchMessagesAsync(acc, s.GoogleClientId, s.GoogleClientSecret, _selectedFolder, searchQuery, maxM));
                            else if (acc.Provider == "MicrosoftGraph")
                                freshMsgs.AddRange(await _msGraph.FetchMessagesAsync(acc, s.MicrosoftClientId, _selectedFolder, searchQuery, maxM));
                            else
                                freshMsgs.AddRange(await _imap.FetchMessagesAsync(acc, _selectedFolder, maxM));
                        }
                        catch (Exception ex) { errors++; Log("[ERR] Mail (" + acc.Email + "): " + ex.Message); }
                    }
                    if (freshMsgs.Count > 0 || !string.IsNullOrWhiteSpace(searchQuery))
                    {
                        freshMsgs.Sort(delegate (MailMessageItem a, MailMessageItem b) { return b.DateUtcTicks.CompareTo(a.DateUtcTicks); });
                        _storage.Data.Messages = freshMsgs;
                    }
                    _mailRenderLimit = 50;
                    await _storage.SaveAsync();
                    UpdateLiveTiles();
                    _dirtyMail = false;
                    RenderMailList();
                    ShowStatus(errors > 0 ? ("Mail sync finished with " + errors + " error(s).") : ("Synced " + _storage.Data.Messages.Count + " emails."), false);
                }
                else if (hub == "PEOPLE")
                {
                    List<ContactItem> fresh = new List<ContactItem>();
                    for (int i = 0; i < _storage.Data.Accounts.Count; i++)
                    {
                        AccountConfig acc = _storage.Data.Accounts[i];
                        if (!acc.Enabled || !acc.SyncContacts) continue;
                        try
                        {
                            if (acc.Provider == "GoogleOAuth")
                                fresh.AddRange(await _google.FetchContactsAsync(acc, s.GoogleClientId, s.GoogleClientSecret));
                            else if (acc.Provider == "MicrosoftGraph")
                                fresh.AddRange(await _msGraph.FetchContactsAsync(acc, s.MicrosoftClientId));
                        }
                        catch (Exception ex) { errors++; Log("[ERR] People (" + acc.Email + "): " + ex.Message); }
                    }
                    if (fresh.Count > 0)
                    {
                        fresh.Sort(delegate (ContactItem a, ContactItem b) { return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase); });
                        _storage.Data.Contacts = fresh;
                    }
                    _peopleRenderLimit = 60;
                    await _storage.SaveAsync();
                    UpdateLiveTiles();
                    _dirtyPeople = false;
                    RenderPeopleList();
                    ShowStatus(errors > 0 ? ("People sync finished with " + errors + " error(s).") : ("Synced " + _storage.Data.Contacts.Count + " contacts."), false);
                }
                else if (hub == "CALENDAR")
                {
                    List<CalendarEventItem> fresh = new List<CalendarEventItem>();
                    for (int i = 0; i < _storage.Data.Accounts.Count; i++)
                    {
                        AccountConfig acc = _storage.Data.Accounts[i];
                        if (!acc.Enabled || !acc.SyncCalendar) continue;
                        try
                        {
                            if (acc.Provider == "GoogleOAuth")
                                fresh.AddRange(await _google.FetchCalendarEventsAsync(acc, s.GoogleClientId, s.GoogleClientSecret, s.DefaultSyncDays));
                            else if (acc.Provider == "MicrosoftGraph")
                                fresh.AddRange(await _msGraph.FetchCalendarEventsAsync(acc, s.MicrosoftClientId, s.DefaultSyncDays));
                        }
                        catch (Exception ex) { errors++; Log("[ERR] Calendar (" + acc.Email + "): " + ex.Message); }
                    }
                    if (fresh.Count > 0)
                    {
                        fresh.Sort(delegate (CalendarEventItem a, CalendarEventItem b) { return a.StartUtcTicks.CompareTo(b.StartUtcTicks); });
                        _storage.Data.Events = fresh;
                    }
                    _calRenderLimit = 60;
                    await _storage.SaveAsync();
                    UpdateLiveTiles();
                    _dirtyCal = false;
                    RenderCalendarList();
                    ShowStatus(errors > 0 ? ("Calendar sync finished with " + errors + " error(s).") : ("Synced " + _storage.Data.Events.Count + " events."), false);
                }
                else if (hub == "TASKS")
                {
                    List<TaskItem> fresh = new List<TaskItem>();
                    for (int i = 0; i < _storage.Data.Accounts.Count; i++)
                    {
                        AccountConfig acc = _storage.Data.Accounts[i];
                        if (!acc.Enabled || !acc.SyncTasks) continue;
                        try
                        {
                            if (acc.Provider == "GoogleOAuth")
                                fresh.AddRange(await _google.FetchTasksAsync(acc, s.GoogleClientId, s.GoogleClientSecret));
                            else if (acc.Provider == "MicrosoftGraph")
                                fresh.AddRange(await _msGraph.FetchTodoTasksAsync(acc, s.MicrosoftClientId));
                        }
                        catch (Exception ex) { errors++; Log("[ERR] Tasks (" + acc.Email + "): " + ex.Message); }
                    }
                    if (fresh.Count > 0) _storage.Data.Tasks = fresh;
                    _tasksRenderLimit = 60;
                    await _storage.SaveAsync();
                    UpdateLiveTiles();
                    _dirtyTasks = false;
                    RenderTasksList();
                    ShowStatus(errors > 0 ? ("Tasks sync finished with " + errors + " error(s).") : ("Synced " + _storage.Data.Tasks.Count + " tasks."), false);
                }
                else if (hub == "NOTES")
                {
                    List<NoteItem> fresh = new List<NoteItem>();
                    for (int i = 0; i < _storage.Data.Accounts.Count; i++)
                    {
                        AccountConfig acc = _storage.Data.Accounts[i];
                        if (!acc.Enabled) continue;
                        try
                        {
                            if (acc.Provider == "GoogleOAuth")
                                fresh.AddRange(await _google.FetchGoogleNotesAsync(acc, s.GoogleClientId, s.GoogleClientSecret));
                            else if (acc.Provider == "MicrosoftGraph")
                                fresh.AddRange(await _msGraph.FetchOneNotePagesAsync(acc, s.MicrosoftClientId));
                        }
                        catch (Exception ex) { errors++; Log("[ERR] Notes (" + acc.Email + "): " + ex.Message); }
                    }
                    if (fresh.Count > 0)
                    {
                        List<NoteItem> localNotes = _storage.Data.Notes.Where(n => n.Source == "Local").ToList();
                        fresh.AddRange(localNotes);
                        _storage.Data.Notes = fresh;
                    }
                    _notesRenderLimit = 50;
                    await _storage.SaveAsync();
                    UpdateLiveTiles();
                    _dirtyNotes = false;
                    RenderNotesList();
                    ShowStatus(errors > 0 ? ("Notes sync finished with " + errors + " error(s).") : ("Synced " + _storage.Data.Notes.Count + " notes."), false);
                }
                await UpdateCacheSizeDisplayAsync();
            }
            finally
            {
                _isSyncing = false;
            }
        }

        private static bool IsInternetAvailable()
        {
            try
            {
                ConnectionProfile profile = NetworkInformation.GetInternetConnectionProfile();
                if (profile == null) return false;
                NetworkConnectivityLevel lvl = profile.GetNetworkConnectivityLevel();
                return lvl == NetworkConnectivityLevel.InternetAccess || lvl == NetworkConnectivityLevel.ConstrainedInternetAccess;
            }
            catch { return true; }
        }

        private async Task SyncAllAsync(bool userTriggered, string searchQuery = "")
        {
            if (_storage.Data.Accounts.Count == 0)
            {
                if (userTriggered) ShowStatus("No accounts linked yet. Tap ACCOUNT at bottom right or swipe to settings.", false);
                return;
            }
            if (!IsInternetAvailable())
            {
                ShowStatus("Offline — showing cached data.", false);
                return;
            }
            if (_isSyncing)
            {
                if (userTriggered) ShowStatus("Sync already in progress...", true);
                return;
            }
            _isSyncing = true;
            try
            {
            ShowStatus("Syncing Metro Workspace...", true);
            Log("[SYNC] Starting sync (" + _storage.Data.Accounts.Count + " accounts, folder=" + _selectedFolder + ").");

            List<MailMessageItem> freshMsgs = new List<MailMessageItem>();
            List<ContactItem> freshContacts = new List<ContactItem>();
            List<CalendarEventItem> freshEvents = new List<CalendarEventItem>();
            List<TaskItem> freshTasks = new List<TaskItem>();
            List<OneDriveItem> freshDrive = new List<OneDriveItem>();
            List<NoteItem> freshNotes = new List<NoteItem>();

            WorkspaceSettings s = _storage.Data.Settings;
            int errors = 0;

            for (int i = 0; i < _storage.Data.Accounts.Count; i++)
            {
                AccountConfig acc = _storage.Data.Accounts[i];
                if (!acc.Enabled) continue;
                int maxM = s.DefaultMaxMessages;

                try
                {
                    if (acc.Provider == "GoogleOAuth")
                    {
                        bool tokenOk = await _google.EnsureValidTokenAsync(acc, s.GoogleClientId, s.GoogleClientSecret);
                        if (!tokenOk)
                        {
                            errors++;
                            string reason = string.IsNullOrWhiteSpace(_google.LastError) ? "Unknown OAuth refresh error" : _google.LastError;
                            Log("[ERR] Google OAuth token refresh failed for " + acc.Email + ": " + reason);
                            continue;
                        }
                        await _storage.SaveAccountsOnlyAsync();

                        Task<List<MailMessageItem>> tMail = acc.SyncEmail
                            ? Task.Run(async () => { try { return await _google.FetchMessagesAsync(acc, s.GoogleClientId, s.GoogleClientSecret, _selectedFolder, searchQuery, maxM); } catch { return new List<MailMessageItem>(); } })
                            : Task.FromResult(new List<MailMessageItem>());

                        bool fullSync = string.IsNullOrWhiteSpace(searchQuery);
                        Task<List<ContactItem>> tCon = (acc.SyncContacts && fullSync)
                            ? Task.Run(async () => { try { return await _google.FetchContactsAsync(acc, s.GoogleClientId, s.GoogleClientSecret); } catch { return new List<ContactItem>(); } })
                            : Task.FromResult(new List<ContactItem>());
                        Task<List<CalendarEventItem>> tCal = (acc.SyncCalendar && fullSync)
                            ? Task.Run(async () => { try { return await _google.FetchCalendarEventsAsync(acc, s.GoogleClientId, s.GoogleClientSecret, s.DefaultSyncDays); } catch { return new List<CalendarEventItem>(); } })
                            : Task.FromResult(new List<CalendarEventItem>());
                        Task<List<TaskItem>> tTask = (acc.SyncTasks && fullSync)
                            ? Task.Run(async () => { try { return await _google.FetchTasksAsync(acc, s.GoogleClientId, s.GoogleClientSecret); } catch { return new List<TaskItem>(); } })
                            : Task.FromResult(new List<TaskItem>());
                        Task<List<OneDriveItem>> tDrive = fullSync
                            ? Task.Run(async () => { try { return await _google.FetchDriveItemsAsync(acc, s.GoogleClientId, s.GoogleClientSecret, _currentDriveFolderId, string.Empty, _driveFilterMode); } catch { return new List<OneDriveItem>(); } })
                            : Task.FromResult(new List<OneDriveItem>());
                        Task<List<NoteItem>> tNotes = fullSync
                            ? Task.Run(async () => { try { return await _google.FetchGoogleNotesAsync(acc, s.GoogleClientId, s.GoogleClientSecret); } catch { return new List<NoteItem>(); } })
                            : Task.FromResult(new List<NoteItem>());

                        await Task.WhenAll(tMail, tCon, tCal, tTask, tDrive, tNotes);

                        if (acc.SyncEmail) { freshMsgs.AddRange(tMail.Result); Log("[OK] Gmail (" + acc.Email + "): " + tMail.Result.Count + " messages."); }
                        if (acc.SyncContacts && fullSync) { freshContacts.AddRange(tCon.Result); Log("[OK] People (" + acc.Email + "): " + tCon.Result.Count + " contacts."); }
                        if (acc.SyncCalendar && fullSync) { freshEvents.AddRange(tCal.Result); Log("[OK] Calendar (" + acc.Email + "): " + tCal.Result.Count + " events."); }
                        if (acc.SyncTasks && fullSync) { freshTasks.AddRange(tTask.Result); Log("[OK] Google Tasks (" + acc.Email + "): " + tTask.Result.Count + " tasks."); }
                        if (fullSync)
                        {
                            _lastDriveError = _google.LastError ?? string.Empty;
                            if (!string.IsNullOrEmpty(_lastDriveError))
                            {
                                errors++;
                                Log("[ERR] Google Drive (" + acc.Email + "): " + _lastDriveError);
                            }
                            else
                            {
                                freshDrive.AddRange(tDrive.Result);
                                Log("[OK] Google Drive (" + acc.Email + "): " + tDrive.Result.Count + " items.");
                            }
                            freshNotes.AddRange(tNotes.Result);
                            Log("[OK] Google Notes (" + acc.Email + "): " + tNotes.Result.Count + " notes.");
                        }
                    }
                    else if (acc.Provider == "MicrosoftGraph")
                    {
                        if (acc.SyncEmail)
                        {
                            List<MailMessageItem> m = await _msGraph.FetchMessagesAsync(acc, s.MicrosoftClientId, _selectedFolder, searchQuery, maxM);
                            freshMsgs.AddRange(m);
                            Log("[OK] Outlook (" + acc.Email + "): " + m.Count + " messages.");
                        }
                        if (acc.SyncContacts && string.IsNullOrWhiteSpace(searchQuery))
                        {
                            List<ContactItem> c = await _msGraph.FetchContactsAsync(acc, s.MicrosoftClientId);
                            freshContacts.AddRange(c);
                            Log("[OK] MS Contacts (" + acc.Email + "): " + c.Count + " contacts.");
                        }
                        if (acc.SyncCalendar && string.IsNullOrWhiteSpace(searchQuery))
                        {
                            List<CalendarEventItem> ev = await _msGraph.FetchCalendarEventsAsync(acc, s.MicrosoftClientId, s.DefaultSyncDays);
                            freshEvents.AddRange(ev);
                            Log("[OK] MS Calendar (" + acc.Email + "): " + ev.Count + " events.");
                        }
                        if (acc.SyncTasks && string.IsNullOrWhiteSpace(searchQuery))
                        {
                            List<TaskItem> tk = await _msGraph.FetchTodoTasksAsync(acc, s.MicrosoftClientId);
                            freshTasks.AddRange(tk);
                            Log("[OK] MS To Do (" + acc.Email + "): " + tk.Count + " tasks.");
                        }
                        if (string.IsNullOrWhiteSpace(searchQuery))
                        {
                            List<OneDriveItem> dr = await _msGraph.FetchOneDriveItemsAsync(acc, s.MicrosoftClientId, _currentDriveFolderId);
                            freshDrive.AddRange(dr);
                            Log("[OK] OneDrive (" + acc.Email + "): " + dr.Count + " items.");

                            List<NoteItem> nt = await _msGraph.FetchOneNotePagesAsync(acc, s.MicrosoftClientId);
                            freshNotes.AddRange(nt);
                            Log("[OK] OneNote (" + acc.Email + "): " + nt.Count + " notes.");
                        }
                    }
                    else
                    {
                        if (acc.SyncEmail)
                        {
                            List<MailMessageItem> m = await _imap.FetchMessagesAsync(acc, _selectedFolder, maxM);
                            if (!string.IsNullOrWhiteSpace(searchQuery))
                            {
                                string q = searchQuery.Trim().ToLowerInvariant();
                                m = m.Where(x => (x.Subject ?? string.Empty).ToLowerInvariant().Contains(q)
                                              || (x.From ?? string.Empty).ToLowerInvariant().Contains(q)
                                              || (x.BodyText ?? string.Empty).ToLowerInvariant().Contains(q)).ToList();
                            }
                            freshMsgs.AddRange(m);
                            Log("[OK] " + acc.Protocol + " (" + acc.Email + "): " + m.Count + " messages.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    errors++;
                    Log("[ERR] " + acc.Email + ": " + ex.Message);
                }
            }

            HashSet<string> prevMailKeys = new HashSet<string>();
            for (int pi = 0; pi < _storage.Data.Messages.Count; pi++)
            {
                MailMessageItem pm = _storage.Data.Messages[pi];
                prevMailKeys.Add((pm.AccountId ?? string.Empty) + "|" + (pm.Uid ?? string.Empty));
            }
            bool hadPreviousCache = (prevMailKeys.Count > 0);
            List<MailMessageItem> newUnreadForToast = new List<MailMessageItem>();

            if (freshMsgs.Count > 0 || !string.IsNullOrWhiteSpace(searchQuery))
            {
                freshMsgs.Sort(delegate (MailMessageItem a, MailMessageItem b) { return b.DateUtcTicks.CompareTo(a.DateUtcTicks); });
                if (hadPreviousCache && string.IsNullOrWhiteSpace(searchQuery))
                {
                    for (int ni = 0; ni < freshMsgs.Count; ni++)
                    {
                        MailMessageItem nm = freshMsgs[ni];
                        string key = (nm.AccountId ?? string.Empty) + "|" + (nm.Uid ?? string.Empty);
                        if (!nm.IsRead && !prevMailKeys.Contains(key))
                        {
                            newUnreadForToast.Add(nm);
                        }
                    }
                }
                _storage.Data.Messages = freshMsgs;
            }
            if (freshContacts.Count > 0)
            {
                freshContacts.Sort(delegate (ContactItem a, ContactItem b) { return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase); });
                _storage.Data.Contacts = freshContacts;
            }
            if (freshEvents.Count > 0)
            {
                freshEvents.Sort(delegate (CalendarEventItem a, CalendarEventItem b) { return a.StartUtcTicks.CompareTo(b.StartUtcTicks); });
                _storage.Data.Events = freshEvents;
            }
            if (freshTasks.Count > 0)
            {
                _storage.Data.Tasks = freshTasks;
            }
            if (freshDrive.Count > 0)
            {
                _storage.Data.DriveItems = freshDrive;
            }
            if (freshNotes.Count > 0)
            {
                List<NoteItem> localNotes = _storage.Data.Notes.Where(n => n.Source == "Local").ToList();
                freshNotes.AddRange(localNotes);
                _storage.Data.Notes = freshNotes;
            }

            await _storage.SaveAsync();
            await UpdateCacheSizeDisplayAsync();
            RenderAllHubs();
            if (newUnreadForToast.Count > 0)
            {
                LiveTileService.ShowNewMailToast(newUnreadForToast, s.EnableToastNotifications);
            }

            if (errors > 0) ShowStatus("Sync finished with " + errors + " error(s). Check Settings console.", false);
            else ShowStatus("Synced " + _storage.Data.Messages.Count + " mails, " + _storage.Data.Contacts.Count + " people, " + _storage.Data.Events.Count + " events, " + _storage.Data.DriveItems.Count + " files.", false);
            }
            finally
            {
                _isSyncing = false;
            }
        }

        private void RenderAllHubs()
        {
            UpdateLiveTiles();
            _dirtyMail = true;
            _dirtyPeople = true;
            _dirtyCal = true;
            _dirtyTasks = true;
            _dirtyDrive = true;
            _dirtyNotes = true;
            int idx = MainPivot != null ? MainPivot.SelectedIndex : 0;
            if (idx == 1) { _dirtyMail = false; RenderMailList(); }
            else if (idx == 2) { _dirtyPeople = false; RenderPeopleList(); }
            else if (idx == 3) { _dirtyCal = false; RenderCalendarList(); }
            else if (idx == 4) { _dirtyTasks = false; RenderTasksList(); }
            else if (idx == 5) { _dirtyDrive = false; RenderDriveList(); }
            else if (idx == 6) { _dirtyNotes = false; RenderNotesList(); }
            else if (idx == 7) { RenderSettingsAccountsList(); }
        }

        private void UpdateLiveTiles()
        {
            int unread = _storage.Data.Messages.Count(m => !m.IsRead);
            int openTasks = _storage.Data.Tasks.Count(t => !t.IsCompleted);
            TileMailCount.Text = unread.ToString();
            TilePeopleCount.Text = _storage.Data.Contacts.Count.ToString();
            TileCalCount.Text = _storage.Data.Events.Count.ToString();
            TileTasksCount.Text = openTasks.ToString();
            TileFilesCount.Text = _storage.Data.DriveItems.Count.ToString();
            TileNotesCount.Text = _storage.Data.Notes.Count.ToString();

            int accCount = _storage.Data.Accounts.Count;
            if (accCount == 0)
            {
                HubStatusHeadline.Text = "No accounts linked yet";
                HubStatusSub.Text = "Tap OAUTH KEYS to save your Google or Microsoft Entra ID keys, then tap + ADD ACCOUNT to connect Mail, People, Calendar, To Do, Drive Files & Notes.";
            }
            else
            {
                HubStatusHeadline.Text = accCount + (accCount == 1 ? " account active" : " accounts active");
                HubStatusSub.Text = unread + " unread  |  " + _storage.Data.Events.Count + " events  |  " + openTasks + " tasks  |  " + _storage.Data.DriveItems.Count + " files  |  " + _storage.Data.Notes.Count + " notes";
            }
            LiveTileService.UpdateTileAndBadge(_storage.Data);
        }

        private void RebuildAccountFilters()
        {
            AccountFilterStrip.Children.Clear();
            AddFilterPill("ALL ACCOUNTS", "ALL", _palette != null ? _palette.AccentColor : Color.FromArgb(255, 0, 171, 169));
            for (int i = 0; i < _storage.Data.Accounts.Count; i++)
            {
                AccountConfig a = _storage.Data.Accounts[i];
                string label = string.IsNullOrWhiteSpace(a.DisplayName) ? a.Email : a.DisplayName;
                Color c = ThemeService.ParseHex(a.ColorHex, Color.FromArgb(255, 0, 171, 169));
                AddFilterPill(label.ToUpperInvariant(), a.Id, c);
            }
        }

        private void AddFilterPill(string label, string id, Color accent)
        {
            bool active = (_selectedAccountId == id);
            Button btn = new Button
            {
                Content = label,
                Tag = id,
                FontSize = 11,
                FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 6, 0),
                Background = active ? new SolidColorBrush(accent) : _palette.SurfaceBrush,
                Foreground = active ? new SolidColorBrush(Colors.White) : _palette.TextSecondaryBrush,
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(0, 0, 0, 2)
            };
            btn.Click += delegate
            {
                _selectedAccountId = id;
                RebuildAccountFilters();
                RenderMailList();
            };
            AccountFilterStrip.Children.Add(btn);
        }

        private void RebuildFolderStrip()
        {
            FolderStrip.Children.Clear();
            for (int i = 0; i < Folders.Length; i++)
            {
                string f = Folders[i];
                bool active = (_selectedFolder == f);
                Button btn = new Button
                {
                    Content = f,
                    FontSize = 11,
                    FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                    Padding = new Thickness(8, 4, 8, 4),
                    Margin = new Thickness(0, 0, 6, 0),
                    Background = new SolidColorBrush(Colors.Transparent),
                    Foreground = active ? _palette.AccentBrush : _palette.TextSecondaryBrush,
                    BorderBrush = active ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0, 0, 0, 2)
                };
                btn.Click += async delegate
                {
                    _selectedFolder = f;
                    RebuildFolderStrip();
                    await SyncSingleHubAsync("MAIL");
                };
                FolderStrip.Children.Add(btn);
            }
        }

        private void RenderMailList()
        {
            MailListPanel.Children.Clear();
            if (_storage.Data.Accounts.Count == 0)
            {
                Border empty = new Border
                {
                    Background = _palette.SurfaceBrush,
                    BorderBrush = _palette.AccentBrush,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(14),
                    Margin = new Thickness(0, 10, 0, 0)
                };
                StackPanel sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = "NO MAIL ACCOUNTS LINKED", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = _palette.AccentBrush, CharacterSpacing = 100 });
                sp.Children.Add(new TextBlock
                {
                    Text = "Add Google Workspace OAuth, Microsoft Entra ID / Outlook, or any IMAP/POP3 account to populate your unified Metro inbox.",
                    FontSize = 13,
                    Foreground = _palette.TextSecondaryBrush,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 12)
                });
                Button addBtn = new Button
                {
                    Content = "+ ADD ACCOUNT NOW",
                    Background = _palette.AccentBrush,
                    Foreground = new SolidColorBrush(Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    FontWeight = FontWeights.SemiBold,
                    Padding = new Thickness(10, 9, 10, 9)
                };
                addBtn.Click += delegate { OpenAccountWizard(); };
                sp.Children.Add(addBtn);
                empty.Child = sp;
                MailListPanel.Children.Add(empty);
                return;
            }

            IEnumerable<MailMessageItem> query = _storage.Data.Messages
                .Where(m => _selectedAccountId == "ALL" || m.AccountId == _selectedAccountId);
            if (_mailQuickFilter == "UNREAD") query = query.Where(m => !m.IsRead);
            else if (_mailQuickFilter == "STARRED") query = query.Where(m => m.IsStarred);
            else if (_mailQuickFilter == "ATTACHMENTS") query = query.Where(m => m.HasAttachments);
            List<MailMessageItem> rawFiltered = query.ToList();
            Dictionary<string, int> threadCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<MailMessageItem> filtered;
            if (_mailGroupThreads)
            {
                filtered = new List<MailMessageItem>();
                foreach (MailMessageItem m in rawFiltered)
                {
                    string normSubj = NormalizeThreadSubject(m.Subject);
                    string key = m.AccountId + "|" + normSubj;
                    if (threadCounts.ContainsKey(key))
                    {
                        threadCounts[key] = threadCounts[key] + 1;
                    }
                    else
                    {
                        threadCounts[key] = 1;
                        filtered.Add(m);
                    }
                }
            }
            else
            {
                filtered = rawFiltered;
            }
            _lastFilteredMail = filtered;

            if (filtered.Count == 0)
            {
                MailListPanel.Children.Add(new TextBlock
                {
                    Text = "No messages in " + _selectedFolder + ". Tap sync in the bottom Metro bar.",
                    FontSize = 13,
                    Foreground = _palette.TextSecondaryBrush,
                    Margin = new Thickness(2, 16, 2, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            bool compact = _storage.Data.Settings.CompactList;
            bool showSnippets = _storage.Data.Settings.ShowSnippets;

            int renderCount = Math.Min(filtered.Count, _mailRenderLimit);
            for (int i = 0; i < renderCount; i++)
            {
                MailMessageItem msg = filtered[i];
                Color accColor = ThemeService.ParseHex(msg.AccountColor, _palette.AccentColor);

                Border rowBorder = new Border
                {
                    Background = msg.IsRead ? _palette.BackgroundBrush : _palette.SurfaceBrush,
                    BorderBrush = _palette.BorderBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1)
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Border strip = new Border { Background = new SolidColorBrush(msg.IsRead ? Color.FromArgb(100, accColor.R, accColor.G, accColor.B) : accColor) };
                Grid.SetColumn(strip, 0);
                g.Children.Add(strip);

                Button tapBtn = new Button
                {
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = compact ? new Thickness(10, 6, 8, 6) : new Thickness(10, 10, 8, 10)
                };
                Grid.SetColumn(tapBtn, 1);

                StackPanel content = new StackPanel();
                Grid topLine = new Grid();
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                string selKey = msg.AccountId + "|" + msg.Uid;
                bool isChecked = _mailSelectMode && _selectedMailKeys.Contains(selKey);
                string tCountKey = msg.AccountId + "|" + NormalizeThreadSubject(msg.Subject);
                int tCount = (_mailGroupThreads && threadCounts.ContainsKey(tCountKey)) ? threadCounts[tCountKey] : 1;
                string prefix = _mailSelectMode ? (isChecked ? "[X] " : "[ ] ") : string.Empty;
                string suffix = (tCount > 1) ? ("  (" + tCount + ")") : string.Empty;

                TextBlock fromTxt = new TextBlock
                {
                    Text = prefix + CleanSenderName(msg.From) + suffix,
                    FontSize = compact ? 14 : 16,
                    FontWeight = msg.IsRead ? FontWeights.Light : FontWeights.SemiBold,
                    Foreground = _palette.TextPrimaryBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(fromTxt, 0);
                topLine.Children.Add(fromTxt);

                StackPanel metaRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (msg.IsStarred)
                {
                    metaRight.Children.Add(new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets"), Text = "\uE735", FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(255, 240, 150, 9)), Margin = new Thickness(0, 1, 5, 0) });
                }
                if (msg.HasAttachments)
                {
                    metaRight.Children.Add(new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets"), Text = "\uE723", FontSize = 11, Foreground = _palette.TextSecondaryBrush, Margin = new Thickness(0, 1, 5, 0) });
                }
                metaRight.Children.Add(new TextBlock { Text = msg.DateText, FontSize = 11, Foreground = msg.IsRead ? _palette.TextSecondaryBrush : _palette.AccentBrush });
                Grid.SetColumn(metaRight, 1);
                topLine.Children.Add(metaRight);
                content.Children.Add(topLine);

                content.Children.Add(new TextBlock
                {
                    Text = msg.Subject,
                    FontSize = compact ? 12 : 13,
                    FontWeight = msg.IsRead ? FontWeights.Normal : FontWeights.SemiBold,
                    Foreground = msg.IsRead ? _palette.TextPrimaryBrush : _palette.AccentBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                });

                if (showSnippets && !string.IsNullOrWhiteSpace(msg.Snippet))
                {
                    content.Children.Add(new TextBlock
                    {
                        Text = msg.Snippet,
                        FontSize = 12,
                        Foreground = _palette.TextSecondaryBrush,
                        MaxLines = compact ? 1 : 2,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                }

                tapBtn.Content = content;
                MailMessageItem captured = msg;
                tapBtn.Click += async delegate
                {
                    if (_mailSelectMode)
                    {
                        string k = captured.AccountId + "|" + captured.Uid;
                        if (_selectedMailKeys.Contains(k)) _selectedMailKeys.Remove(k);
                        else _selectedMailKeys.Add(k);
                        MailBulkCountText.Text = _selectedMailKeys.Count + " selected";
                        RenderMailList();
                        return;
                    }
                    if (_selectedFolder == "DRAFTS" || captured.Folder == "DRAFTS")
                    {
                        OpenCompose(captured.To ?? string.Empty, captured.Cc ?? string.Empty, captured.Subject ?? string.Empty, captured.BodyText ?? string.Empty);
                    }
                    else
                    {
                        await OpenReaderAsync(captured);
                    }
                };

                g.Children.Add(tapBtn);
                rowBorder.Child = g;
                AttachSwipeGesture(
                    rowBorder,
                    async delegate { await DeleteMailItemAsync(captured); },
                    async delegate { await ToggleMailReadItemAsync(captured); }
                );
                MailListPanel.Children.Add(rowBorder);
            }

            if (filtered.Count > renderCount)
            {
                Button moreBtn = new Button
                {
                    Content = "SHOW MORE (" + (filtered.Count - renderCount) + " MORE)",
                    Background = _palette.SurfaceBrush,
                    Foreground = _palette.AccentBrush,
                    BorderBrush = _palette.BorderBrush,
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 8, 0, 12),
                    Padding = new Thickness(10, 10, 10, 10)
                };
                moreBtn.Click += delegate
                {
                    _mailRenderLimit += 60;
                    RenderMailList();
                };
                MailListPanel.Children.Add(moreBtn);
            }
        }

        private async Task DeleteMailItemAsync(MailMessageItem msg)
        {
            if (msg == null) return;
            if (_storage.Data.Settings.ConfirmBeforeDelete)
            {
                MessageDialog dlg = new MessageDialog("Move this email to Trash?", "Delete Message");
                dlg.Commands.Add(new UICommand("Delete"));
                dlg.Commands.Add(new UICommand("Cancel"));
                IUICommand res = await dlg.ShowAsync();
                if (res == null || res.Label != "Delete") return;
            }
            AccountConfig acc = FindAccount(msg.AccountId);
            if (acc != null)
            {
                if (acc.Provider == "GoogleOAuth")
                    await _google.TrashMessageAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, msg.Uid);
                else if (acc.Provider == "MicrosoftGraph")
                    await _msGraph.DeleteMessageAsync(acc, _storage.Data.Settings.MicrosoftClientId, msg.Uid);
            }
            _storage.Data.Messages.Remove(msg);
            if (_currentMessage == msg)
            {
                _currentMessage = null;
                ReaderOverlay.Visibility = Visibility.Collapsed;
            }
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderMailList();
            ShowStatus("Message moved to Trash.", false);
        }

        private async Task ToggleMailReadItemAsync(MailMessageItem msg)
        {
            if (msg == null) return;
            msg.IsRead = !msg.IsRead;
            await UpdateRemoteMessageFlagsAsync(msg, msg.IsRead, null);
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderMailList();
            ShowStatus(msg.IsRead ? "Marked as read." : "Marked as unread.", false);
        }

        private async void MarkAllReadBtn_Click(object sender, RoutedEventArgs e)
        {
            List<MailMessageItem> unread = _storage.Data.Messages
                .Where(m => !m.IsRead && (_selectedAccountId == "ALL" || m.AccountId == _selectedAccountId))
                .ToList();
            if (unread.Count == 0)
            {
                ShowStatus("All visible messages are already read.", false);
                return;
            }
            ShowStatus("Marking " + unread.Count + " messages as read...", true);
            for (int i = 0; i < unread.Count; i++)
            {
                unread[i].IsRead = true;
                await UpdateRemoteMessageFlagsAsync(unread[i], true, null);
            }
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderMailList();
            ShowStatus("Marked " + unread.Count + " messages as read.", false);
        }

        private async Task OpenReaderAsync(MailMessageItem msg)
        {
            _currentMessage = msg;
            _readerHtmlMode = true;
            _readerAllowRemoteImages = _storage.Data.Settings.AutoLoadRemoteImages;
            ReaderSubjectText.Text = msg.Subject;
            ReaderFromText.Text = "FROM: " + msg.From;
            string meta = "To: " + msg.To;
            if (!string.IsNullOrWhiteSpace(msg.Cc)) meta += "  |  Cc: " + msg.Cc;
            meta += "  |  " + msg.DateText + "  |  " + msg.AccountEmail;
            ReaderMetaText.Text = meta;
            ReaderStarIcon.Text = msg.IsStarred ? "\uE735" : "\uE734";
            ReaderStarIcon.Foreground = msg.IsStarred ? new SolidColorBrush(Color.FromArgb(255, 240, 150, 9)) : _palette.TextPrimaryBrush;

            double fs = 14;
            if (_storage.Data.Settings.FontSize == "Small") fs = 12;
            else if (_storage.Data.Settings.FontSize == "Large") fs = 17;
            ReaderPlainText.FontSize = fs;
            ReaderPlainText.Text = string.IsNullOrWhiteSpace(msg.BodyText) ? msg.Snippet : msg.BodyText;

            _currentUnsubscribeTarget = ExtractUnsubscribeTarget(msg);
            ReaderUnsubscribeBar.Visibility = string.IsNullOrEmpty(_currentUnsubscribeTarget) ? Visibility.Collapsed : Visibility.Visible;

            ReaderHtmlToggleBtn.Visibility = Visibility.Visible;
            ReaderHtmlToggleBtn.Content = "TEXT";
            ReaderThemeBtn.Content = _readerLightSheet ? "DARK" : "LIGHT";

            UpdateReaderNavButtons();
            RenderReaderAttachments(msg);
            RenderReaderBodyHtml(msg);
            ReaderOverlay.Visibility = Visibility.Visible;

            bool needsCid = !string.IsNullOrEmpty(msg.BodyHtml) && msg.BodyHtml.IndexOf("cid:", StringComparison.OrdinalIgnoreCase) >= 0;
            AccountConfig attAcc = FindAccount(msg.AccountId);

            if (attAcc != null && attAcc.Provider == "MicrosoftGraph" && (msg.HasAttachments || needsCid))
            {
                bool alreadyHaveAtts = msg.Attachments != null && msg.Attachments.Count > 0;
                if (!alreadyHaveAtts)
                {
                    List<EmailAttachmentItem> fetched = await _msGraph.FetchAttachmentsAsync(attAcc, _storage.Data.Settings.MicrosoftClientId, msg.Uid);
                    if (fetched.Count > 0)
                    {
                        msg.Attachments = fetched;
                        if (_currentMessage == msg)
                        {
                            RenderReaderAttachments(msg);
                            if (needsCid && _readerHtmlMode) RenderReaderBodyHtml(msg);
                        }
                    }
                }
            }
            else if (attAcc != null && attAcc.Provider == "GoogleOAuth" && needsCid && msg.Attachments != null)
            {
                bool loadedAnyCid = false;
                for (int i = 0; i < msg.Attachments.Count; i++)
                {
                    EmailAttachmentItem a = msg.Attachments[i];
                    if (a != null && !string.IsNullOrEmpty(a.ContentId) && (a.InlineData == null || a.InlineData.Length == 0) && !string.IsNullOrEmpty(a.AttachmentId))
                    {
                        byte[] raw = await _google.DownloadAttachmentAsync(attAcc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, msg.Uid, a.AttachmentId);
                        if (raw != null && raw.Length > 0)
                        {
                            a.InlineData = raw;
                            loadedAnyCid = true;
                        }
                    }
                }
                if (loadedAnyCid && _currentMessage == msg && _readerHtmlMode)
                {
                    RenderReaderBodyHtml(msg);
                }
            }

            if (!msg.IsRead && _storage.Data.Settings.MarkReadOnOpen)
            {
                msg.IsRead = true;
                UpdateLiveTiles();
                RenderMailList();
                await UpdateRemoteMessageFlagsAsync(msg, true, null);
                await _storage.SaveAsync();
            }
        }

        private void ReaderBackBtn_Click(object sender, RoutedEventArgs e)
        {
            ReaderOverlay.Visibility = Visibility.Collapsed;
            try { ReaderWebView.NavigateToString(""); } catch { }
        }

        private void UpdateReaderNavButtons()
        {
            if (_currentMessage == null || _lastFilteredMail == null || _lastFilteredMail.Count == 0)
            {
                ReaderPrevBtn.IsEnabled = false;
                ReaderNextBtn.IsEnabled = false;
                return;
            }
            int idx = _lastFilteredMail.IndexOf(_currentMessage);
            ReaderPrevBtn.IsEnabled = idx > 0;
            ReaderNextBtn.IsEnabled = idx >= 0 && idx < _lastFilteredMail.Count - 1;
        }

        private async void ReaderPrevBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null || _lastFilteredMail == null) return;
            int idx = _lastFilteredMail.IndexOf(_currentMessage);
            if (idx > 0) await OpenReaderAsync(_lastFilteredMail[idx - 1]);
        }

        private async void ReaderNextBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null || _lastFilteredMail == null) return;
            int idx = _lastFilteredMail.IndexOf(_currentMessage);
            if (idx >= 0 && idx < _lastFilteredMail.Count - 1) await OpenReaderAsync(_lastFilteredMail[idx + 1]);
        }

        private void MailQuickFilter_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn == null) return;
            string tag = btn.Tag as string;
            if (string.IsNullOrEmpty(tag)) return;
            _mailQuickFilter = tag;
            _mailRenderLimit = 50;
            Button[] chips = new[] { FilterAllBtn, FilterUnreadBtn, FilterStarredBtn, FilterAttachBtn };
            for (int i = 0; i < chips.Length; i++)
            {
                if (chips[i] == null) continue;
                bool active = string.Equals(chips[i].Tag as string, _mailQuickFilter, StringComparison.OrdinalIgnoreCase);
                chips[i].Background = active ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent);
                chips[i].Foreground = active ? new SolidColorBrush(Colors.White) : _palette.TextPrimaryBrush;
            }
            RenderMailList();
        }

        private void ReaderFromText_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_currentMessage == null) return;
            string addr = ExtractEmailAddress(_currentMessage.From);
            if (!string.IsNullOrWhiteSpace(addr))
            {
                CopyToClipboard(addr);
                ShowStatus("Copied sender address: " + addr, false);
            }
        }

        private void ReaderThemeBtn_Click(object sender, RoutedEventArgs e)
        {
            _readerLightSheet = !_readerLightSheet;
            ReaderThemeBtn.Content = _readerLightSheet ? "DARK" : "LIGHT";
            if (_currentMessage != null && _readerHtmlMode) RenderReaderBodyHtml(_currentMessage);
        }

        private void ReaderShowImagesBtn_Click(object sender, RoutedEventArgs e)
        {
            _readerAllowRemoteImages = true;
            ReaderRemoteImgBar.Visibility = Visibility.Collapsed;
            if (_currentMessage != null && _readerHtmlMode) RenderReaderBodyHtml(_currentMessage);
        }

        private async void ReaderUnsubscribeBtn_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentUnsubscribeTarget)) return;
            if (_currentUnsubscribeTarget.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            {
                HandleMailtoUri(_currentUnsubscribeTarget);
                return;
            }
            try
            {
                await Launcher.LaunchUriAsync(new Uri(_currentUnsubscribeTarget));
            }
            catch (Exception ex)
            {
                ShowStatus("Could not open unsubscribe link: " + ex.Message, false);
            }
        }

        private static string ExtractUnsubscribeTarget(MailMessageItem msg)
        {
            if (msg == null) return string.Empty;
            if (!string.IsNullOrWhiteSpace(msg.ListUnsubscribe))
            {
                Match hm = Regex.Match(msg.ListUnsubscribe, "<(https?://[^>]+)>", RegexOptions.IgnoreCase);
                if (hm.Success) return hm.Groups[1].Value.Trim();
                Match mm = Regex.Match(msg.ListUnsubscribe, "<(mailto:[^>]+)>", RegexOptions.IgnoreCase);
                if (mm.Success) return mm.Groups[1].Value.Trim();
            }
            if (!string.IsNullOrWhiteSpace(msg.BodyHtml))
            {
                Match m = Regex.Match(msg.BodyHtml, "<a[^>]+href=[\"'](https?://[^\"']+)[\"'][^>]*>[^<]*unsubscribe[^<]*</a>", RegexOptions.IgnoreCase);
                if (m.Success) return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value.Trim());
            }
            return string.Empty;
        }

        private void RenderReaderBodyHtml(MailMessageItem msg)
        {
            if (msg == null) return;
            string rawHtml = msg.BodyHtml;
            bool isRich = !string.IsNullOrWhiteSpace(rawHtml);
            string bodyContent;
            if (isRich)
            {
                bodyContent = SanitizeEmailHtml(rawHtml);
                bodyContent = InlineCidImages(bodyContent, msg.Attachments);
            }
            else
            {
                string plain = string.IsNullOrWhiteSpace(msg.BodyText) ? (msg.Snippet ?? string.Empty) : msg.BodyText;
                bodyContent = ConvertPlainTextToClickableHtml(plain);
            }

            bool hasRemoteImgs = Regex.IsMatch(bodyContent, "<img\\b[^>]*\\bsrc\\s*=\\s*[\"']?https?://", RegexOptions.IgnoreCase);
            if (hasRemoteImgs && !_readerAllowRemoteImages)
            {
                ReaderRemoteImgBar.Visibility = Visibility.Visible;
                bodyContent = Regex.Replace(bodyContent, "(<img\\b[^>]*?)\\bsrc\\s*=\\s*([\"']?https?://[^\"'\\s>]+[\"']?)", "$1data-blocked-src=$2", RegexOptions.IgnoreCase);
            }
            else
            {
                ReaderRemoteImgBar.Visibility = Visibility.Collapsed;
            }

            string bg = _readerLightSheet ? "#ffffff" : "#000000";
            string fg = _readerLightSheet ? "#1a1a1a" : "#ececec";
            string linkColor = _readerLightSheet ? "#0078D7" : "#00ABA9";
            int px = 14;
            if (_storage.Data.Settings.FontSize == "Small") px = 12;
            else if (_storage.Data.Settings.FontSize == "Large") px = 17;

            string fullHtml = "<!DOCTYPE html><html><head><meta charset='utf-8'/><meta name='viewport' content='width=device-width,initial-scale=1'/>"
                + "<style>html,body{margin:0;padding:10px 12px;background:" + bg + ";color:" + fg + ";font-family:'Segoe UI',sans-serif;font-size:" + px + "px;line-height:1.45;word-wrap:break-word;overflow-wrap:break-word;}"
                + "img{max-width:100% !important;height:auto !important;}table{max-width:100% !important;}a{color:" + linkColor + ";word-break:break-word;}pre{white-space:pre-wrap;}</style>"
                + "<script>document.addEventListener('click',function(e){var t=e.target;if(t&&t.tagName==='IMG'&&t.src){e.preventDefault();e.stopPropagation();try{window.external.notify('img:'+t.src);}catch(ex){}}},true);</script>"
                + "</head><body>" + bodyContent + "</body></html>";

            ReaderPlainScroll.Visibility = Visibility.Collapsed;
            ReaderWebView.Visibility = Visibility.Visible;
            ReaderWebView.NavigateToString(fullHtml);
        }

        private static string SanitizeEmailHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string s = Regex.Replace(html, "<script\\b[^>]*>[\\s\\S]*?</script>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<iframe\\b[^>]*>[\\s\\S]*?</iframe>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<(object|embed|applet)\\b[^>]*>[\\s\\S]*?</\\1>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "\\son[a-z]+\\s*=\\s*(\"[^\"]*\"|'[^']*'|[^\\s>]+)", "", RegexOptions.IgnoreCase);
            return s;
        }

        private static string InlineCidImages(string html, List<EmailAttachmentItem> attachments)
        {
            if (string.IsNullOrEmpty(html) || attachments == null || attachments.Count == 0) return html;
            if (html.IndexOf("cid:", StringComparison.OrdinalIgnoreCase) < 0) return html;

            string result = html;
            for (int i = 0; i < attachments.Count; i++)
            {
                EmailAttachmentItem att = attachments[i];
                if (att == null || string.IsNullOrEmpty(att.ContentId) || att.InlineData == null || att.InlineData.Length == 0) continue;
                string mime = string.IsNullOrEmpty(att.MimeType) ? "image/png" : att.MimeType;
                string dataUri = "data:" + mime + ";base64," + Convert.ToBase64String(att.InlineData);
                string pattern = "cid:" + Regex.Escape(att.ContentId);
                result = Regex.Replace(result, pattern, dataUri, RegexOptions.IgnoreCase);
            }
            return result;
        }

        private static string ConvertPlainTextToClickableHtml(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            string esc = System.Net.WebUtility.HtmlEncode(text);
            esc = Regex.Replace(esc, "(https?://[^\\s<>\"]+)", "<a href=\"$1\">$1</a>", RegexOptions.IgnoreCase);
            esc = Regex.Replace(esc, "(?<![\\w/])(www\\.[^\\s<>\"]+)", "<a href=\"https://$1\">$1</a>", RegexOptions.IgnoreCase);
            esc = Regex.Replace(esc, "\\b([A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\\.[A-Za-z]{2,})\\b", "<a href=\"mailto:$1\">$1</a>");
            return "<div style='white-space:pre-wrap;'>" + esc + "</div>";
        }

        private async void ReaderWebView_NavigationStarting(WebView sender, WebViewNavigationStartingEventArgs args)
        {
            if (args == null || args.Uri == null) return;
            string scheme = (args.Uri.Scheme ?? string.Empty).ToLowerInvariant();
            if (scheme == "http" || scheme == "https" || scheme == "mailto" || scheme == "tel")
            {
                args.Cancel = true;
                await OpenExternalLinkAsync(args.Uri);
            }
        }

        private async void ReaderWebView_NewWindowRequested(WebView sender, WebViewNewWindowRequestedEventArgs args)
        {
            if (args == null || args.Uri == null) return;
            args.Handled = true;
            await OpenExternalLinkAsync(args.Uri);
        }


        private static string NormalizeThreadSubject(string subj)
        {
            if (string.IsNullOrWhiteSpace(subj)) return "(no subject)";
            string s = Regex.Replace(subj.Trim(), "^((re|fwd|fw)\\s*:\\s*)+", "", RegexOptions.IgnoreCase).Trim();
            return string.IsNullOrEmpty(s) ? "(no subject)" : s.ToLowerInvariant();
        }

        private void MailThreadsToggle_Click(object sender, RoutedEventArgs e)
        {
            _mailGroupThreads = !_mailGroupThreads;
            FilterThreadsBtn.Background = _mailGroupThreads ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent);
            FilterThreadsBtn.Foreground = _mailGroupThreads ? new SolidColorBrush(Colors.White) : _palette.TextPrimaryBrush;
            RenderMailList();
            ShowStatus(_mailGroupThreads ? "Conversation threads grouped." : "Showing all individual messages.", false);
        }

        private void MailSelectModeToggle_Click(object sender, RoutedEventArgs e)
        {
            _mailSelectMode = !_mailSelectMode;
            _selectedMailKeys.Clear();
            MailBulkBar.Visibility = _mailSelectMode ? Visibility.Visible : Visibility.Collapsed;
            MailBulkCountText.Text = "0 selected";
            FilterSelectBtn.Background = _mailSelectMode ? _palette.AccentBrush : new SolidColorBrush(Colors.Transparent);
            FilterSelectBtn.Foreground = _mailSelectMode ? new SolidColorBrush(Colors.White) : _palette.TextPrimaryBrush;
            RenderMailList();
        }

        private List<MailMessageItem> GetSelectedBulkMessages()
        {
            return _storage.Data.Messages
                .Where(m => _selectedMailKeys.Contains(m.AccountId + "|" + m.Uid))
                .ToList();
        }

        private async void BulkMarkReadBtn_Click(object sender, RoutedEventArgs e)
        {
            List<MailMessageItem> list = GetSelectedBulkMessages();
            if (list.Count == 0) return;
            foreach (MailMessageItem m in list) m.IsRead = true;
            await _storage.SaveAsync();
            UpdateLiveTiles();
            ShowStatus("Marked " + list.Count + " message(s) read.", false);
            MailSelectModeToggle_Click(null, null);
        }

        private async void BulkArchiveBtn_Click(object sender, RoutedEventArgs e)
        {
            List<MailMessageItem> list = GetSelectedBulkMessages();
            if (list.Count == 0) return;
            int count = list.Count;
            foreach (MailMessageItem m in list)
            {
                _storage.Data.Messages.Remove(m);
                try
                {
                    AccountConfig acc = FindAccount(m.AccountId);
                    if (acc != null && acc.Provider == "GoogleOAuth")
                        await _google.ArchiveMessageAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, m.Uid);
                    else if (acc != null && acc.Provider == "MicrosoftGraph")
                        await _msGraph.ArchiveMessageAsync(acc, _storage.Data.Settings.MicrosoftClientId, m.Uid);
                }
                catch { }
            }
            await _storage.SaveAsync();
            UpdateLiveTiles();
            ShowStatus("Archived " + count + " message(s).", false);
            MailSelectModeToggle_Click(null, null);
        }

        private async void BulkDeleteBtn_Click(object sender, RoutedEventArgs e)
        {
            List<MailMessageItem> list = GetSelectedBulkMessages();
            if (list.Count == 0) return;
            int count = list.Count;
            foreach (MailMessageItem m in list)
            {
                _storage.Data.Messages.Remove(m);
                try
                {
                    AccountConfig acc = FindAccount(m.AccountId);
                    if (acc != null && acc.Provider == "GoogleOAuth")
                        await _google.TrashMessageAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, m.Uid);
                    else if (acc != null && acc.Provider == "MicrosoftGraph")
                        await _msGraph.DeleteMessageAsync(acc, _storage.Data.Settings.MicrosoftClientId, m.Uid);
                }
                catch { }
            }
            await _storage.SaveAsync();
            UpdateLiveTiles();
            ShowStatus("Deleted " + count + " message(s).", false);
            MailSelectModeToggle_Click(null, null);
        }

        private async void ReaderWebView_ScriptNotify(object sender, NotifyEventArgs e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Value)) return;
            string val = e.Value;
            if (!val.StartsWith("img:", StringComparison.OrdinalIgnoreCase)) return;
            string src = val.Substring(4).Trim();
            if (string.IsNullOrEmpty(src)) return;

            try
            {
                byte[] imgBytes = null;
                string fileName = "email_image.jpg";
                string mime = "image/jpeg";

                if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = src.IndexOf(',');
                    if (comma > 0)
                    {
                        string hdr = src.Substring(5, comma - 5);
                        if (hdr.IndexOf("image/png", StringComparison.OrdinalIgnoreCase) >= 0) { mime = "image/png"; fileName = "email_image.png"; }
                        else if (hdr.IndexOf("image/gif", StringComparison.OrdinalIgnoreCase) >= 0) { mime = "image/gif"; fileName = "email_image.gif"; }
                        imgBytes = Convert.FromBase64String(src.Substring(comma + 1));
                    }
                }
                else if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    ShowStatus("Loading image for zoom viewer...", false);
                    using (System.Net.Http.HttpClient hc = new System.Net.Http.HttpClient())
                    {
                        imgBytes = await hc.GetByteArrayAsync(src);
                    }
                    try
                    {
                        string seg = Path.GetFileName(new Uri(src).AbsolutePath);
                        if (!string.IsNullOrWhiteSpace(seg) && seg.IndexOf('.') > 0) fileName = seg;
                    }
                    catch { }
                }

                if (imgBytes != null && imgBytes.Length > 0)
                {
                    EmailAttachmentItem inlineAtt = new EmailAttachmentItem
                    {
                        FileName = fileName,
                        MimeType = mime,
                        SizeBytes = imgBytes.Length,
                        InlineData = imgBytes
                    };
                    await OpenInAppImageViewerAsync(inlineAtt, imgBytes);
                }
            }
            catch (Exception ex)
            {
                ShowStatus("Could not open inline image: " + ex.Message, false);
            }
        }

        private async Task OpenExternalLinkAsync(Uri uri)
        {
            if (uri == null) return;
            string scheme = (uri.Scheme ?? string.Empty).ToLowerInvariant();
            if (scheme == "mailto")
            {
                HandleMailtoUri(uri.OriginalString);
                return;
            }
            if (scheme == "http" || scheme == "https")
            {
                OpenInAppBrowser(uri);
                return;
            }
            try
            {
                await Launcher.LaunchUriAsync(uri);
            }
            catch (Exception ex)
            {
                ShowStatus("Could not open link: " + ex.Message, false);
            }
        }

        private void OpenInAppBrowser(Uri uri)
        {
            if (uri == null) return;
            _currentBrowserUrl = uri.AbsoluteUri;
            BrowserUrlText.Text = uri.Host + uri.PathAndQuery;
            BrowserProgressBar.Visibility = Visibility.Visible;
            InAppBrowserOverlay.Visibility = Visibility.Visible;
            try
            {
                InAppBrowserWebView.Navigate(uri);
            }
            catch (Exception ex)
            {
                BrowserProgressBar.Visibility = Visibility.Collapsed;
                ShowStatus("Browser error: " + ex.Message, false);
            }
        }

        private void CloseInAppBrowser()
        {
            InAppBrowserOverlay.Visibility = Visibility.Collapsed;
            BrowserProgressBar.Visibility = Visibility.Collapsed;
            try { InAppBrowserWebView.NavigateToString(""); } catch { }
        }

        private void BrowserCloseBtn_Click(object sender, RoutedEventArgs e)
        {
            CloseInAppBrowser();
        }

        private void BrowserBackBtn_Click(object sender, RoutedEventArgs e)
        {
            if (InAppBrowserWebView.CanGoBack) InAppBrowserWebView.GoBack();
            else CloseInAppBrowser();
        }

        private void BrowserReloadBtn_Click(object sender, RoutedEventArgs e)
        {
            try { InAppBrowserWebView.Refresh(); } catch { }
        }

        private async void BrowserOpenEdgeBtn_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_currentBrowserUrl)) return;
            try { await Launcher.LaunchUriAsync(new Uri(_currentBrowserUrl)); }
            catch (Exception ex) { ShowStatus("Could not open Edge: " + ex.Message, false); }
        }

        private void InAppBrowserWebView_NavigationStarting(WebView sender, WebViewNavigationStartingEventArgs args)
        {
            BrowserProgressBar.Visibility = Visibility.Visible;
            if (args != null && args.Uri != null)
            {
                string sc = (args.Uri.Scheme ?? string.Empty).ToLowerInvariant();
                if (sc == "http" || sc == "https")
                {
                    _currentBrowserUrl = args.Uri.AbsoluteUri;
                    BrowserUrlText.Text = args.Uri.Host + args.Uri.PathAndQuery;
                }
            }
        }

        private void InAppBrowserWebView_NavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            BrowserProgressBar.Visibility = Visibility.Collapsed;
        }

        private void InAppBrowserWebView_NewWindowRequested(WebView sender, WebViewNewWindowRequestedEventArgs args)
        {
            if (args != null && args.Uri != null)
            {
                args.Handled = true;
                OpenInAppBrowser(args.Uri);
            }
        }

        private static bool IsImageAttachment(EmailAttachmentItem att)
        {
            if (att == null) return false;
            if (!string.IsNullOrEmpty(att.MimeType) && att.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return true;
            string ext = (Path.GetExtension(att.FileName ?? string.Empty) ?? string.Empty).ToLowerInvariant();
            return ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".gif" || ext == ".bmp" || ext == ".webp";
        }

        private async Task OpenInAppImageViewerAsync(EmailAttachmentItem att, byte[] data)
        {
            _currentImageViewerAtt = att;
            _currentImageViewerBytes = data;
            ImageViewerTitleText.Text = string.IsNullOrWhiteSpace(att.FileName) ? "Image" : att.FileName;
            try
            {
                using (InMemoryRandomAccessStream ms = new InMemoryRandomAccessStream())
                {
                    await ms.WriteAsync(data.AsBuffer());
                    ms.Seek(0);
                    BitmapImage bmp = new BitmapImage();
                    await bmp.SetSourceAsync(ms);
                    ImageViewerImg.Source = bmp;
                }
                ImageViewerScroll.ChangeView(0, 0, 1.0f, true);
                ImageViewerOverlay.Visibility = Visibility.Visible;
                ShowStatus("Viewing " + ImageViewerTitleText.Text + " (pinch to zoom).", false);
            }
            catch (Exception ex)
            {
                ShowStatus("Could not preview image in-app: " + ex.Message, false);
            }
        }

        private void CloseImageViewer()
        {
            ImageViewerOverlay.Visibility = Visibility.Collapsed;
            ImageViewerImg.Source = null;
            _currentImageViewerAtt = null;
            _currentImageViewerBytes = null;
        }

        private void ImageViewerCloseBtn_Click(object sender, RoutedEventArgs e)
        {
            CloseImageViewer();
        }

        private async void ImageViewerSaveBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentImageViewerAtt == null || _currentImageViewerBytes == null) return;
            try
            {
                FileSavePicker picker = new FileSavePicker();
                picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
                picker.SuggestedFileName = Path.GetFileNameWithoutExtension(_currentImageViewerAtt.FileName);
                string ext = Path.GetExtension(_currentImageViewerAtt.FileName);
                if (string.IsNullOrWhiteSpace(ext)) ext = ".jpg";
                picker.FileTypeChoices.Add("Image (" + ext + ")", new List<string> { ext });
                StorageFile target = await picker.PickSaveFileAsync();
                if (target != null)
                {
                    await FileIO.WriteBytesAsync(target, _currentImageViewerBytes);
                    ShowStatus("Saved " + target.Name + ".", false);
                }
            }
            catch (Exception ex)
            {
                ShowStatus("Save error: " + ex.Message, false);
            }
        }

        private async void ImageViewerExternalBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentImageViewerAtt == null || _currentImageViewerBytes == null) return;
            try
            {
                string safeName = string.IsNullOrWhiteSpace(_currentImageViewerAtt.FileName) ? "image.jpg" : _currentImageViewerAtt.FileName;
                StorageFile tmp = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(safeName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBytesAsync(tmp, _currentImageViewerBytes);
                await Launcher.LaunchFileAsync(tmp);
            }
            catch (Exception ex)
            {
                ShowStatus("External open error: " + ex.Message, false);
            }
        }

        private void HandleMailtoUri(string mailto)
        {
            string s = mailto.Substring(7);
            string to = s;
            string subj = string.Empty;
            string body = string.Empty;
            int qIdx = s.IndexOf('?');
            if (qIdx >= 0)
            {
                to = Uri.UnescapeDataString(s.Substring(0, qIdx));
                string qs = s.Substring(qIdx + 1);
                string[] pairs = qs.Split('&');
                for (int i = 0; i < pairs.Length; i++)
                {
                    int eq = pairs[i].IndexOf('=');
                    if (eq <= 0) continue;
                    string k = pairs[i].Substring(0, eq).ToLowerInvariant();
                    string v = Uri.UnescapeDataString(pairs[i].Substring(eq + 1));
                    if (k == "subject") subj = v;
                    else if (k == "body") body = v;
                }
            }
            else
            {
                to = Uri.UnescapeDataString(to);
            }
            ReaderOverlay.Visibility = Visibility.Collapsed;
            OpenCompose(to, string.Empty, subj, body);
        }

        private void RenderReaderAttachments(MailMessageItem msg)
        {
            ReaderAttachmentsPanel.Children.Clear();
            List<EmailAttachmentItem> visibleAtts = (msg != null && msg.Attachments != null)
                ? msg.Attachments.Where(a => a != null && !a.IsInline).ToList()
                : new List<EmailAttachmentItem>();
            if (visibleAtts.Count == 0)
            {
                ReaderAttachmentsBorder.Visibility = Visibility.Collapsed;
                return;
            }
            ReaderAttachmentsBorder.Visibility = Visibility.Visible;
            for (int i = 0; i < visibleAtts.Count; i++)
            {
                EmailAttachmentItem att = visibleAtts[i];
                Grid g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                string szLabel = att.SizeBytes > 0 ? (" (" + FormatBytesShort(att.SizeBytes) + ")") : string.Empty;
                TextBlock tb = new TextBlock
                {
                    Text = att.FileName + szLabel,
                    FontSize = 12,
                    Foreground = _palette.TextPrimaryBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(tb, 0);
                g.Children.Add(tb);

                Button openBtn = new Button
                {
                    Content = "OPEN",
                    FontSize = 10,
                    Background = _palette.AccentBrush,
                    Foreground = new SolidColorBrush(Colors.White),
                    Padding = new Thickness(8, 3, 8, 3),
                    Margin = new Thickness(6, 0, 4, 0)
                };
                Button saveBtn = new Button
                {
                    Content = "SAVE",
                    FontSize = 10,
                    Background = _palette.SurfaceAltBrush,
                    Foreground = _palette.TextPrimaryBrush,
                    BorderBrush = _palette.AccentBrush,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 3, 8, 3)
                };

                MailMessageItem capMsg = msg;
                EmailAttachmentItem capAtt = att;
                openBtn.Click += async delegate { await HandleAttachmentActionAsync(capMsg, capAtt, false); };
                saveBtn.Click += async delegate { await HandleAttachmentActionAsync(capMsg, capAtt, true); };

                Grid.SetColumn(openBtn, 1);
                Grid.SetColumn(saveBtn, 2);
                g.Children.Add(openBtn);
                g.Children.Add(saveBtn);
                ReaderAttachmentsPanel.Children.Add(g);
            }
        }

        private async Task HandleAttachmentActionAsync(MailMessageItem msg, EmailAttachmentItem att, bool savePicker)
        {
            if (msg == null || att == null) return;
            ShowStatus("Downloading " + att.FileName + "...", true);
            byte[] data = att.InlineData;
            if (data == null || data.Length == 0)
            {
                AccountConfig acc = FindAccount(msg.AccountId);
                if (acc != null && acc.Provider == "GoogleOAuth")
                {
                    data = await _google.DownloadAttachmentAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, msg.Uid, att.AttachmentId);
                    att.InlineData = data;
                }
            }
            if (data == null || data.Length == 0)
            {
                ShowStatus("Could not download attachment " + att.FileName + ".", false);
                return;
            }

            try
            {
                if (savePicker)
                {
                    FileSavePicker picker = new FileSavePicker();
                    picker.SuggestedStartLocation = PickerLocationId.Downloads;
                    picker.SuggestedFileName = Path.GetFileNameWithoutExtension(att.FileName);
                    string ext = Path.GetExtension(att.FileName);
                    if (string.IsNullOrWhiteSpace(ext)) ext = ".bin";
                    picker.FileTypeChoices.Add("Attachment (" + ext + ")", new List<string> { ext });
                    StorageFile target = await picker.PickSaveFileAsync();
                    if (target != null)
                    {
                        await FileIO.WriteBytesAsync(target, data);
                        ShowStatus("Saved " + target.Name + ".", false);
                    }
                    else
                    {
                        ShowStatus("Save cancelled.", false);
                    }
                }
                else if (IsImageAttachment(att))
                {
                    await OpenInAppImageViewerAsync(att, data);
                }
                else
                {
                    string safeName = string.IsNullOrWhiteSpace(att.FileName) ? "attachment.bin" : att.FileName;
                    StorageFile tmp = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(safeName, CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteBytesAsync(tmp, data);
                    await Launcher.LaunchFileAsync(tmp);
                    ShowStatus("Opened " + safeName + ".", false);
                }
            }
            catch (Exception ex)
            {
                ShowStatus("Attachment error: " + ex.Message, false);
            }
        }

        private static string FormatBytesShort(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("F1") + " MB";
        }

        private void ReaderHtmlToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null) return;
            _readerHtmlMode = !_readerHtmlMode;
            if (_readerHtmlMode)
            {
                RenderReaderBodyHtml(_currentMessage);
                ReaderHtmlToggleBtn.Content = "TEXT";
            }
            else
            {
                ReaderRemoteImgBar.Visibility = Visibility.Collapsed;
                ReaderPlainScroll.Visibility = Visibility.Visible;
                ReaderWebView.Visibility = Visibility.Collapsed;
                ReaderHtmlToggleBtn.Content = "HTML";
            }
        }

        private async void ReaderStarBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null) return;
            _currentMessage.IsStarred = !_currentMessage.IsStarred;
            ReaderStarIcon.Text = _currentMessage.IsStarred ? "\uE735" : "\uE734";
            ReaderStarIcon.Foreground = _currentMessage.IsStarred ? new SolidColorBrush(Color.FromArgb(255, 240, 150, 9)) : _palette.TextPrimaryBrush;
            await UpdateRemoteMessageFlagsAsync(_currentMessage, null, _currentMessage.IsStarred);
            await _storage.SaveAsync();
            RenderMailList();
        }

        private async void ReaderUnreadBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null) return;
            _currentMessage.IsRead = !_currentMessage.IsRead;
            await UpdateRemoteMessageFlagsAsync(_currentMessage, _currentMessage.IsRead, null);
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderMailList();
            ShowStatus(_currentMessage.IsRead ? "Marked as read." : "Marked as unread.", false);
        }

        private async void ReaderArchiveBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null) return;
            AccountConfig acc = FindAccount(_currentMessage.AccountId);
            bool ok = false;
            if (acc != null)
            {
                if (acc.Provider == "GoogleOAuth")
                    ok = await _google.ArchiveMessageAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, _currentMessage.Uid);
                else if (acc.Provider == "MicrosoftGraph")
                    ok = await _msGraph.ArchiveMessageAsync(acc, _storage.Data.Settings.MicrosoftClientId, _currentMessage.Uid);
            }
            _storage.Data.Messages.Remove(_currentMessage);
            _currentMessage = null;
            ReaderOverlay.Visibility = Visibility.Collapsed;
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderMailList();
            ShowStatus(ok ? "Message archived." : "Removed from Inbox view.", false);
        }

        private async void ReaderDeleteBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null) return;
            if (_storage.Data.Settings.ConfirmBeforeDelete)
            {
                MessageDialog dlg = new MessageDialog("Move this email to Trash?", "Delete Message");
                dlg.Commands.Add(new UICommand("Delete"));
                dlg.Commands.Add(new UICommand("Cancel"));
                IUICommand res = await dlg.ShowAsync();
                if (res == null || res.Label != "Delete") return;
            }

            AccountConfig acc = FindAccount(_currentMessage.AccountId);
            if (acc != null)
            {
                if (acc.Provider == "GoogleOAuth")
                    await _google.TrashMessageAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, _currentMessage.Uid);
                else if (acc.Provider == "MicrosoftGraph")
                    await _msGraph.DeleteMessageAsync(acc, _storage.Data.Settings.MicrosoftClientId, _currentMessage.Uid);
            }

            _storage.Data.Messages.Remove(_currentMessage);
            _currentMessage = null;
            ReaderOverlay.Visibility = Visibility.Collapsed;
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderMailList();
            ShowStatus("Message moved to Trash.", false);
        }

        private async Task UpdateRemoteMessageFlagsAsync(MailMessageItem msg, bool? isRead, bool? isStarred)
        {
            AccountConfig acc = FindAccount(msg.AccountId);
            if (acc == null) return;
            try
            {
                if (acc.Provider == "GoogleOAuth")
                    await _google.ModifyMessageFlagsAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, msg.Uid, isRead, isStarred);
                else if (acc.Provider == "MicrosoftGraph")
                    await _msGraph.UpdateMessageFlagsAsync(acc, _storage.Data.Settings.MicrosoftClientId, msg.Uid, isRead, isStarred);
            }
            catch { }
        }

        private void ComposeTopBtn_Click(object sender, RoutedEventArgs e) { OpenCompose(string.Empty, string.Empty, string.Empty, string.Empty); }

        private void ReplyBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null) return;
            string subj = _currentMessage.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? _currentMessage.Subject : ("Re: " + _currentMessage.Subject);
            OpenCompose(ExtractEmailAddress(_currentMessage.From), string.Empty, subj, "\n\n--- On " + _currentMessage.DateText + ", " + _currentMessage.From + " wrote ---\n" + _currentMessage.BodyText);
        }

        private void ReplyAllBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null) return;
            string subj = _currentMessage.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? _currentMessage.Subject : ("Re: " + _currentMessage.Subject);
            OpenCompose(ExtractEmailAddress(_currentMessage.From), _currentMessage.Cc, subj, "\n\n--- On " + _currentMessage.DateText + ", " + _currentMessage.From + " wrote ---\n" + _currentMessage.BodyText);
        }

        private void ForwardBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentMessage == null) return;
            string subj = _currentMessage.Subject.StartsWith("Fwd:", StringComparison.OrdinalIgnoreCase) ? _currentMessage.Subject : ("Fwd: " + _currentMessage.Subject);
            OpenCompose(string.Empty, string.Empty, subj, "\n\n--- Forwarded message ---\nFrom: " + _currentMessage.From + "\nSubject: " + _currentMessage.Subject + "\n\n" + _currentMessage.BodyText);
        }

        private void OpenCompose(string to, string cc, string subject, string bodyPrefix)
        {
            if (_storage.Data.Accounts.Count == 0)
            {
                ShowStatus("Add an email account first.", false);
                return;
            }
            ComposeFromCombo.Items.Clear();
            for (int i = 0; i < _storage.Data.Accounts.Count; i++)
            {
                AccountConfig a = _storage.Data.Accounts[i];
                ComposeFromCombo.Items.Add(new ComboBoxItem { Content = a.Email + " (" + a.Provider + ")", Tag = a.Id });
            }
            int pickIdx = 0;
            if (_currentMessage != null && !string.IsNullOrEmpty(_currentMessage.AccountId))
            {
                for (int i = 0; i < _storage.Data.Accounts.Count; i++)
                {
                    if (_storage.Data.Accounts[i].Id == _currentMessage.AccountId) { pickIdx = i; break; }
                }
            }
            if (ComposeFromCombo.Items.Count > 0) ComposeFromCombo.SelectedIndex = pickIdx;

            _composeAttachments.Clear();
            RenderComposeAttachments();

            ComposeToBox.Text = to ?? string.Empty;
            ComposeCcBox.Text = cc ?? string.Empty;
            ComposeBccBox.Text = string.Empty;
            ComposeSubjectBox.Text = subject ?? string.Empty;
            string sig = _storage.Data.Settings.DefaultSignature;
            ComposeBodyBox.Text = (bodyPrefix ?? string.Empty) + (string.IsNullOrWhiteSpace(sig) ? string.Empty : ("\n\n" + sig));
            ComposeOverlay.Visibility = Visibility.Visible;
        }

        private void ComposeCancelBtn_Click(object sender, RoutedEventArgs e)
        {
            _composeAttachments.Clear();
            RenderComposeAttachments();
            ComposeOverlay.Visibility = Visibility.Collapsed;
        }

        private async void ComposeAttachBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                FileOpenPicker picker = new FileOpenPicker();
                picker.ViewMode = PickerViewMode.List;
                picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                picker.FileTypeFilter.Add("*");
                StorageFile file = await picker.PickSingleFileAsync();
                if (file == null) return;

                IBuffer buf = await FileIO.ReadBufferAsync(file);
                byte[] bytes = buf.ToArray();
                if (bytes == null || bytes.Length == 0)
                {
                    ShowStatus("Selected file is empty.", false);
                    return;
                }
                if (bytes.Length > 20 * 1024 * 1024)
                {
                    ShowStatus("Attachment exceeds 20 MB limit.", false);
                    return;
                }

                _composeAttachments.Add(new EmailAttachmentItem
                {
                    FileName = file.Name,
                    MimeType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
                    SizeBytes = bytes.Length,
                    InlineData = bytes
                });
                RenderComposeAttachments();
                ShowStatus("Attached " + file.Name + " (" + FormatBytesShort(bytes.Length) + ").", false);
            }
            catch (Exception ex)
            {
                ShowStatus("Attach failed: " + ex.Message, false);
            }
        }

        private void RenderComposeAttachments()
        {
            ComposeAttachmentsPanel.Children.Clear();
            for (int i = 0; i < _composeAttachments.Count; i++)
            {
                EmailAttachmentItem att = _composeAttachments[i];
                Border b = new Border
                {
                    Background = _palette.SurfaceAltBrush,
                    BorderBrush = _palette.AccentBrush,
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    Padding = new Thickness(8, 5, 6, 5),
                    Margin = new Thickness(0, 0, 0, 4)
                };
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                TextBlock tb = new TextBlock
                {
                    Text = att.FileName + " (" + FormatBytesShort(att.SizeBytes) + ")",
                    FontSize = 12,
                    Foreground = _palette.TextPrimaryBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(tb, 0);
                g.Children.Add(tb);

                Button rem = new Button
                {
                    Content = "REMOVE",
                    FontSize = 10,
                    Background = new SolidColorBrush(Color.FromArgb(255, 229, 20, 0)),
                    Foreground = new SolidColorBrush(Colors.White),
                    Padding = new Thickness(6, 3, 6, 3),
                    Margin = new Thickness(6, 0, 0, 0)
                };
                EmailAttachmentItem captured = att;
                rem.Click += delegate
                {
                    _composeAttachments.Remove(captured);
                    RenderComposeAttachments();
                };
                Grid.SetColumn(rem, 1);
                g.Children.Add(rem);

                b.Child = g;
                ComposeAttachmentsPanel.Children.Add(b);
            }
        }

        private async void ComposeDraftBtn_Click(object sender, RoutedEventArgs e)
        {
            ComboBoxItem sel = ComposeFromCombo.SelectedItem as ComboBoxItem;
            if (sel == null) return;
            AccountConfig acc = FindAccount(sel.Tag as string);
            if (acc == null) return;

            ShowStatus("Saving draft...", true);
            string err = string.Empty;
            if (acc.Provider == "GoogleOAuth")
                err = await _google.SaveDraftAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, ComposeToBox.Text.Trim(), ComposeCcBox.Text.Trim(), ComposeBccBox.Text.Trim(), ComposeSubjectBox.Text.Trim(), ComposeBodyBox.Text, _composeAttachments);
            else if (acc.Provider == "MicrosoftGraph")
                err = await _msGraph.SaveDraftAsync(acc, _storage.Data.Settings.MicrosoftClientId, ComposeToBox.Text.Trim(), ComposeCcBox.Text.Trim(), ComposeBccBox.Text.Trim(), ComposeSubjectBox.Text.Trim(), ComposeBodyBox.Text, _composeAttachments);
            else
                err = "Cloud draft saving is supported for Gmail and Outlook accounts.";

            if (string.IsNullOrEmpty(err))
            {
                _composeAttachments.Clear();
                RenderComposeAttachments();
                ComposeOverlay.Visibility = Visibility.Collapsed;
                Log("[DRAFT] Saved draft (" + ComposeSubjectBox.Text.Trim() + ")");
                ShowStatus("Draft saved to server.", false);
            }
            else
            {
                Log("[ERR] Draft failed: " + err);
                ShowStatus(err, false);
            }
        }

        private async void ComposeSendBtn_Click(object sender, RoutedEventArgs e)
        {
            ComboBoxItem sel = ComposeFromCombo.SelectedItem as ComboBoxItem;
            if (sel == null) return;
            AccountConfig acc = FindAccount(sel.Tag as string);
            if (acc == null) return;
            if (string.IsNullOrWhiteSpace(ComposeToBox.Text))
            {
                ShowStatus("Enter at least one recipient in To.", false);
                return;
            }

            ShowStatus("Sending mail via " + acc.Provider + "...", true);
            string err = string.Empty;
            if (acc.Provider == "GoogleOAuth")
                err = await _google.SendMessageAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, ComposeToBox.Text.Trim(), ComposeCcBox.Text.Trim(), ComposeBccBox.Text.Trim(), ComposeSubjectBox.Text.Trim(), ComposeBodyBox.Text, _composeAttachments);
            else if (acc.Provider == "MicrosoftGraph")
                err = await _msGraph.SendMessageAsync(acc, _storage.Data.Settings.MicrosoftClientId, ComposeToBox.Text.Trim(), ComposeCcBox.Text.Trim(), ComposeBccBox.Text.Trim(), ComposeSubjectBox.Text.Trim(), ComposeBodyBox.Text, _composeAttachments);
            else
                err = await _imap.SendSmtpAsync(acc, ComposeToBox.Text.Trim(), ComposeCcBox.Text.Trim(), ComposeBccBox.Text.Trim(), ComposeSubjectBox.Text.Trim(), ComposeBodyBox.Text, _composeAttachments);

            if (string.IsNullOrEmpty(err))
            {
                _composeAttachments.Clear();
                RenderComposeAttachments();
                ComposeOverlay.Visibility = Visibility.Collapsed;
                Log("[SENT] To " + ComposeToBox.Text.Trim());
                ShowStatus("Email sent successfully.", false);
            }
            else
            {
                Log("[ERR] Send failed: " + err);
                ShowStatus(err, false);
            }
        }

        // ==================== PEOPLE HUB ====================
        private void PeopleSearchBox_TextChanged(object sender, TextChangedEventArgs e) { RenderPeopleList(); }

        private void ToggleNewContactBtn_Click(object sender, RoutedEventArgs e)
        {
            NewContactForm.Visibility = (NewContactForm.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void SaveContactBtn_Click(object sender, RoutedEventArgs e)
        {
            string name = (ContactNameBox.Text ?? string.Empty).Trim();
            string email = (ContactEmailBox.Text ?? string.Empty).Trim();
            string phone = (ContactPhoneBox.Text ?? string.Empty).Trim();
            string company = (ContactCompanyBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ShowStatus("Enter a contact name.", false);
                return;
            }
            AccountConfig gAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "GoogleOAuth");
            AccountConfig msAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "MicrosoftGraph");
            string err = string.Empty;
            if (gAcc != null)
            {
                ShowStatus("Saving contact to Google Contacts...", true);
                err = await _google.CreateContactAsync(gAcc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, name, email, phone, company);
            }
            else if (msAcc != null)
            {
                ShowStatus("Saving contact to Outlook People...", true);
                err = await _msGraph.CreateContactAsync(msAcc, _storage.Data.Settings.MicrosoftClientId, name, email, phone, company);
            }
            else
            {
                _storage.Data.Contacts.Insert(0, new ContactItem { Id = Guid.NewGuid().ToString("N"), DisplayName = name, Email = email, Phone = phone, Source = "Local" });
                await _storage.SaveAsync();
            }

            if (string.IsNullOrEmpty(err))
            {
                ContactNameBox.Text = string.Empty;
                ContactEmailBox.Text = string.Empty;
                ContactPhoneBox.Text = string.Empty;
                ContactCompanyBox.Text = string.Empty;
                NewContactForm.Visibility = Visibility.Collapsed;
                if (gAcc != null || msAcc != null) await SyncAllAsync(false);
                else RenderPeopleList();
                ShowStatus("Contact saved.", false);
            }
            else
            {
                ShowStatus(err, false);
            }
        }

        private async Task DeleteContactItemAsync(ContactItem c)
        {
            if (c == null) return;
            if (_storage.Data.Settings.ConfirmBeforeDelete)
            {
                MessageDialog dlg = new MessageDialog("Delete contact '" + c.DisplayName + "'?", "Delete Contact");
                dlg.Commands.Add(new UICommand("Delete"));
                dlg.Commands.Add(new UICommand("Cancel"));
                IUICommand res = await dlg.ShowAsync();
                if (res == null || res.Label != "Delete") return;
            }
            AccountConfig acc = FindAccount(c.AccountId);
            if (acc != null && acc.Provider == "GoogleOAuth")
                await _google.DeleteContactAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, c.Id);
            else if (acc != null && acc.Provider == "MicrosoftGraph")
                await _msGraph.DeleteContactAsync(acc, _storage.Data.Settings.MicrosoftClientId, c.Id);
            _storage.Data.Contacts.Remove(c);
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderPeopleList();
            ShowStatus("Contact deleted.", false);
        }

        private void RenderPeopleList()
        {
            PeopleListPanel.Children.Clear();
            string q = (PeopleSearchBox.Text ?? string.Empty).Trim().ToLowerInvariant();
            List<ContactItem> list = _storage.Data.Contacts.Where(c =>
                string.IsNullOrEmpty(q)
                || (c.DisplayName ?? string.Empty).ToLowerInvariant().Contains(q)
                || (c.Email ?? string.Empty).ToLowerInvariant().Contains(q)
                || (c.Phone ?? string.Empty).ToLowerInvariant().Contains(q)).ToList();

            if (list.Count == 0)
            {
                PeopleListPanel.Children.Add(new TextBlock
                {
                    Text = "No contacts synced yet. Connect Google OAuth or Microsoft Entra ID and tap sync.",
                    FontSize = 13,
                    Foreground = _palette.TextSecondaryBrush,
                    Margin = new Thickness(2, 16, 2, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            int pCount = Math.Min(list.Count, _peopleRenderLimit);
            for (int i = 0; i < pCount; i++)
            {
                ContactItem c = list[i];
                Border row = new Border
                {
                    Background = _palette.BackgroundBrush,
                    BorderBrush = _palette.BorderBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(0, 8, 0, 8)
                };
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border tile = new Border
                {
                    Width = 44,
                    Height = 44,
                    Background = _palette.AccentBrush,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };
                tile.Child = new TextBlock
                {
                    Text = GetMonogram(c.DisplayName),
                    FontSize = 18,
                    FontWeight = FontWeights.Light,
                    Foreground = new SolidColorBrush(Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(tile, 0);
                g.Children.Add(tile);

                StackPanel info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock { Text = c.DisplayName, FontSize = 16, FontWeight = FontWeights.Light, Foreground = _palette.TextPrimaryBrush, TextTrimming = TextTrimming.CharacterEllipsis });
                if (!string.IsNullOrWhiteSpace(c.Email))
                    info.Children.Add(new TextBlock { Text = c.Email, FontSize = 12, Foreground = _palette.AccentBrush, TextTrimming = TextTrimming.CharacterEllipsis });
                if (!string.IsNullOrWhiteSpace(c.Phone))
                    info.Children.Add(new TextBlock { Text = c.Phone, FontSize = 12, Foreground = _palette.TextSecondaryBrush });
                Grid.SetColumn(info, 1);
                g.Children.Add(info);

                StackPanel acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (!string.IsNullOrWhiteSpace(c.Phone))
                {
                    Button callBtn = new Button { Content = "CALL", FontSize = 11, Background = new SolidColorBrush(Colors.Transparent), Foreground = _palette.TextPrimaryBrush, BorderBrush = _palette.TextPrimaryBrush, BorderThickness = new Thickness(2), Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 4, 0) };
                    string phone = c.Phone;
                    callBtn.Click += async delegate { try { await Launcher.LaunchUriAsync(new Uri("tel:" + phone)); } catch { } };
                    acts.Children.Add(callBtn);
                }
                if (!string.IsNullOrWhiteSpace(c.Email))
                {
                    Button mailBtn = new Button { Content = "MAIL", FontSize = 11, Background = _palette.AccentBrush, Foreground = new SolidColorBrush(Colors.White), BorderThickness = new Thickness(0), Padding = new Thickness(8, 6, 8, 6) };
                    string email = c.Email;
                    mailBtn.Click += delegate { OpenCompose(email, string.Empty, string.Empty, string.Empty); };
                    acts.Children.Add(mailBtn);
                }
                Grid.SetColumn(acts, 2);
                g.Children.Add(acts);

                row.Child = g;
                ContactItem capContact = c;
                AttachSwipeGesture(
                    row,
                    async delegate { await DeleteContactItemAsync(capContact); },
                    async delegate
                    {
                        if (!string.IsNullOrWhiteSpace(capContact.Email))
                        {
                            OpenCompose(capContact.Email, string.Empty, string.Empty, string.Empty);
                        }
                        else if (!string.IsNullOrWhiteSpace(capContact.Phone))
                        {
                            try { await Launcher.LaunchUriAsync(new Uri("tel:" + capContact.Phone)); } catch { }
                        }
                        else
                        {
                            ShowStatus("No email or phone on this contact.", false);
                        }
                    }
                );
                PeopleListPanel.Children.Add(row);
            }
            if (list.Count > pCount)
            {
                Button moreP = new Button { Content = "SHOW MORE (" + (list.Count - pCount) + " MORE)", Background = _palette.SurfaceBrush, Foreground = _palette.AccentBrush, BorderBrush = _palette.BorderBrush, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 12), Padding = new Thickness(10) };
                moreP.Click += delegate { _peopleRenderLimit += 60; RenderPeopleList(); };
                PeopleListPanel.Children.Add(moreP);
            }
        }

        private async void ExportLumiaContactsBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_storage.Data.Contacts.Count == 0)
            {
                ShowStatus("No contacts to export. Sync Google or Outlook first.", false);
                return;
            }
            ShowStatus("Exporting contacts to Lumia People app...", true);
            int count = await _google.ExportContactsToLumiaAsync(_storage.Data.Contacts);
            Log("[OK] Exported " + count + " contacts to Lumia ContactStore.");
            ShowStatus("Exported " + count + " contacts to Lumia People app.", false);
        }

        // ==================== CALENDAR HUB ====================
        private void CalRangeToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            _calShowAllTime = !_calShowAllTime;
            CalRangeToggleBtn.Content = _calShowAllTime ? "ALL TIME" : "UPCOMING";
            RenderCalendarList();
        }

        private void ToggleNewEventBtn_Click(object sender, RoutedEventArgs e)
        {
            NewEventForm.Visibility = (NewEventForm.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;
            if (string.IsNullOrWhiteSpace(EventDateBox.Text)) EventDateBox.Text = DateTime.Now.ToString("yyyy-MM-dd");
            if (string.IsNullOrWhiteSpace(EventTimeBox.Text)) EventTimeBox.Text = DateTime.Now.AddHours(1).ToString("HH:00");
        }

        private async void SaveEventBtn_Click(object sender, RoutedEventArgs e)
        {
            AccountConfig gAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "GoogleOAuth");
            AccountConfig msAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "MicrosoftGraph");
            if (gAcc == null && msAcc == null)
            {
                ShowStatus("Connect Google OAuth or Microsoft Entra ID first to create events.", false);
                return;
            }
            if (string.IsNullOrWhiteSpace(EventTitleBox.Text))
            {
                ShowStatus("Enter an event title.", false);
                return;
            }
            DateTime dt;
            if (!DateTime.TryParse(EventDateBox.Text.Trim() + " " + EventTimeBox.Text.Trim(), out dt))
            {
                dt = DateTime.Now.AddHours(1);
            }
            int durMins = 60;
            int parsedDur;
            if (int.TryParse((EventDurationBox.Text ?? string.Empty).Trim(), out parsedDur) && parsedDur > 0)
            {
                durMins = parsedDur;
            }
            bool allDay = EventAllDayCheck.IsChecked == true;

            string err = string.Empty;
            if (gAcc != null)
            {
                ShowStatus("Creating event in Google Calendar...", true);
                err = await _google.CreateCalendarEventAsync(gAcc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, EventTitleBox.Text.Trim(), dt, durMins, EventLocationBox.Text.Trim(), allDay);
            }
            else if (msAcc != null)
            {
                ShowStatus("Creating event in Outlook Calendar...", true);
                err = await _msGraph.CreateCalendarEventAsync(msAcc, _storage.Data.Settings.MicrosoftClientId, EventTitleBox.Text.Trim(), dt, durMins, EventLocationBox.Text.Trim(), allDay);
            }

            if (string.IsNullOrEmpty(err))
            {
                EventTitleBox.Text = string.Empty;
                EventLocationBox.Text = string.Empty;
                EventAllDayCheck.IsChecked = false;
                NewEventForm.Visibility = Visibility.Collapsed;
                await SyncAllAsync(true);
            }
            else
            {
                ShowStatus(err, false);
            }
        }

        private async Task DeleteCalendarEventAsync(CalendarEventItem capEv)
        {
            if (capEv == null) return;
            if (_storage.Data.Settings.ConfirmBeforeDelete)
            {
                MessageDialog dlg = new MessageDialog("Delete event '" + capEv.Title + "'?", "Delete Event");
                dlg.Commands.Add(new UICommand("Delete"));
                dlg.Commands.Add(new UICommand("Cancel"));
                IUICommand res = await dlg.ShowAsync();
                if (res == null || res.Label != "Delete") return;
            }
            AccountConfig evAcc = FindAccount(capEv.AccountId);
            if (evAcc != null && evAcc.Provider == "GoogleOAuth")
                await _google.DeleteCalendarEventAsync(evAcc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, capEv.Id);
            else if (evAcc != null && evAcc.Provider == "MicrosoftGraph")
                await _msGraph.DeleteCalendarEventAsync(evAcc, _storage.Data.Settings.MicrosoftClientId, capEv.Id);
            _storage.Data.Events.Remove(capEv);
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderCalendarList();
            ShowStatus("Event deleted.", false);
        }

        private void RenderCalendarList()
        {
            CalendarListPanel.Children.Clear();
            CalendarHeaderDate.Text = DateTime.Now.ToString("dddd, MMM d").ToUpperInvariant();
            long cutoffTicks = DateTime.UtcNow.AddHours(-6).Ticks;
            List<CalendarEventItem> list = _calShowAllTime
                ? _storage.Data.Events.ToList()
                : _storage.Data.Events.Where(ev => ev.StartUtcTicks == 0 || ev.StartUtcTicks >= cutoffTicks).ToList();

            if (list.Count == 0)
            {
                CalendarListPanel.Children.Add(new TextBlock
                {
                    Text = _calShowAllTime ? "No events synced. Sync Google or Outlook to load your agenda." : "No upcoming events. Tap UPCOMING to switch to ALL TIME or sync.",
                    FontSize = 13,
                    Foreground = _palette.TextSecondaryBrush,
                    Margin = new Thickness(2, 16, 2, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            int cCount = Math.Min(list.Count, _calRenderLimit);
            for (int i = 0; i < cCount; i++)
            {
                CalendarEventItem ev = list[i];
                Color c = ThemeService.ParseHex(ev.ColorHex, _palette.AccentColor);
                DateTime localDt = ev.StartUtcTicks > 0 ? new DateTime(ev.StartUtcTicks, DateTimeKind.Utc).ToLocalTime() : DateTime.Now;

                Border row = new Border
                {
                    Background = _palette.BackgroundBrush,
                    BorderBrush = _palette.BorderBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(0, 10, 0, 10)
                };
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border dateTile = new Border
                {
                    Width = 52,
                    Height = 52,
                    Background = new SolidColorBrush(c),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top
                };
                StackPanel dSp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                dSp.Children.Add(new TextBlock { Text = localDt.ToString("dd"), FontSize = 22, FontWeight = FontWeights.Light, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center, LineHeight = 23 });
                dSp.Children.Add(new TextBlock { Text = localDt.ToString("MMM").ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center });
                dateTile.Child = dSp;
                Grid.SetColumn(dateTile, 0);
                g.Children.Add(dateTile);

                StackPanel sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = ev.Title, FontSize = 16, FontWeight = FontWeights.Light, Foreground = _palette.TextPrimaryBrush, TextWrapping = TextWrapping.Wrap });
                string when = string.IsNullOrWhiteSpace(ev.EndText) ? ev.StartText : (ev.StartText + " - " + ev.EndText);
                sp.Children.Add(new TextBlock { Text = when, FontSize = 12, Foreground = _palette.AccentBrush, Margin = new Thickness(0, 2, 0, 0) });
                if (!string.IsNullOrWhiteSpace(ev.Location))
                    sp.Children.Add(new TextBlock { Text = ev.Location, FontSize = 12, Foreground = _palette.TextSecondaryBrush, Margin = new Thickness(0, 2, 0, 0) });
                Grid.SetColumn(sp, 1);
                g.Children.Add(sp);

                Button delEvBtn = new Button
                {
                    Content = "DEL",
                    FontSize = 10,
                    Background = _palette.SurfaceAltBrush,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 229, 20, 0)),
                    Padding = new Thickness(6, 4, 6, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 0, 0)
                };
                CalendarEventItem capEv = ev;
                delEvBtn.Click += async delegate { await DeleteCalendarEventAsync(capEv); };
                Grid.SetColumn(delEvBtn, 2);
                g.Children.Add(delEvBtn);

                row.Child = g;
                string copyEvText = capEv.Title + "\n" + when + (string.IsNullOrWhiteSpace(capEv.Location) ? string.Empty : ("\n" + capEv.Location));
                AttachSwipeGesture(
                    row,
                    async delegate { await DeleteCalendarEventAsync(capEv); },
                    delegate { CopyTextToClipboard(copyEvText, "Event details copied to clipboard."); }
                );
                CalendarListPanel.Children.Add(row);
            }
            if (list.Count > cCount)
            {
                Button moreC = new Button { Content = "SHOW MORE (" + (list.Count - cCount) + " MORE)", Background = _palette.SurfaceBrush, Foreground = _palette.AccentBrush, BorderBrush = _palette.BorderBrush, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 12), Padding = new Thickness(10) };
                moreC.Click += delegate { _calRenderLimit += 60; RenderCalendarList(); };
                CalendarListPanel.Children.Add(moreC);
            }
        }

        // ==================== TASKS HUB (GOOGLE TASKS + MICROSOFT TO DO) ====================
        private void HideDoneTasksBtn_Click(object sender, RoutedEventArgs e)
        {
            _hideDoneTasks = !_hideDoneTasks;
            HideDoneTasksBtn.Content = _hideDoneTasks ? "SHOW DONE" : "HIDE DONE";
            RenderTasksList();
        }

        private async void AddTaskBtn_Click(object sender, RoutedEventArgs e)
        {
            string title = (NewTaskBox.Text ?? string.Empty).Trim();
            string due = (NewTaskDueBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(title)) return;
            NewTaskBox.Text = string.Empty;
            NewTaskDueBox.Text = string.Empty;

            AccountConfig gAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "GoogleOAuth");
            AccountConfig msAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "MicrosoftGraph");

            if (gAcc != null)
            {
                ShowStatus("Saving task to Google Tasks...", true);
                string err = await _google.AddTaskAsync(gAcc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, title, string.Empty, due);
                if (string.IsNullOrEmpty(err))
                {
                    await SyncAllAsync(false);
                    return;
                }
                ShowStatus(err, false);
            }
            else if (msAcc != null)
            {
                ShowStatus("Saving task to Microsoft To Do...", true);
                string err = await _msGraph.AddTodoTaskAsync(msAcc, _storage.Data.Settings.MicrosoftClientId, title, due);
                if (string.IsNullOrEmpty(err))
                {
                    await SyncAllAsync(false);
                    return;
                }
                ShowStatus(err, false);
            }
            else
            {
                _storage.Data.Tasks.Insert(0, new TaskItem { Id = Guid.NewGuid().ToString("N"), Title = title, DueText = due, Source = "Local" });
                await _storage.SaveAsync();
                UpdateLiveTiles();
                RenderTasksList();
            }
        }

        private async Task ToggleTaskItemAsync(TaskItem captured, bool newState)
        {
            if (captured == null) return;
            captured.IsCompleted = newState;
            AccountConfig acc = FindAccount(captured.AccountId);
            if (acc != null && acc.Provider == "GoogleOAuth")
            {
                await _google.ToggleTaskCompleteAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, captured);
            }
            else if (acc != null && acc.Provider == "MicrosoftGraph")
            {
                await _msGraph.ToggleTodoTaskAsync(acc, _storage.Data.Settings.MicrosoftClientId, captured);
            }
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderTasksList();
            ShowStatus(captured.IsCompleted ? "Task completed." : "Task reopened.", false);
        }

        private async Task DeleteTaskItemAsync(TaskItem captured)
        {
            if (captured == null) return;
            AccountConfig tkAcc = FindAccount(captured.AccountId);
            if (tkAcc != null && tkAcc.Provider == "GoogleOAuth")
                await _google.DeleteTaskAsync(tkAcc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, captured);
            else if (tkAcc != null && tkAcc.Provider == "MicrosoftGraph")
                await _msGraph.DeleteTodoTaskAsync(tkAcc, _storage.Data.Settings.MicrosoftClientId, captured);
            _storage.Data.Tasks.Remove(captured);
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderTasksList();
            ShowStatus("Task deleted.", false);
        }

        private void RenderTasksList()
        {
            TasksListPanel.Children.Clear();
            List<TaskItem> list = _hideDoneTasks
                ? _storage.Data.Tasks.Where(t => !t.IsCompleted).ToList()
                : _storage.Data.Tasks.ToList();

            if (list.Count == 0)
            {
                TasksListPanel.Children.Add(new TextBlock
                {
                    Text = _hideDoneTasks ? "All tasks completed! Tap SHOW DONE to view them." : "No tasks yet. Type a task above or sync Google Tasks / Microsoft To Do.",
                    FontSize = 13,
                    Foreground = _palette.TextSecondaryBrush,
                    Margin = new Thickness(2, 16, 2, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            int tCount = Math.Min(list.Count, _tasksRenderLimit);
            for (int i = 0; i < tCount; i++)
            {
                TaskItem tk = list[i];
                Border row = new Border
                {
                    Background = _palette.BackgroundBrush,
                    BorderBrush = _palette.BorderBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(0, 8, 0, 8)
                };
                Grid tGrid = new Grid();
                tGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                tGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                StackPanel sp = new StackPanel();
                CheckBox cb = new CheckBox
                {
                    Content = tk.Title + (string.IsNullOrWhiteSpace(tk.DueText) ? string.Empty : ("  [" + tk.DueText + "]")),
                    IsChecked = tk.IsCompleted,
                    FontSize = 15,
                    FontWeight = FontWeights.Light,
                    Foreground = tk.IsCompleted ? _palette.TextMutedBrush : _palette.TextPrimaryBrush
                };
                TaskItem captured = tk;
                cb.Click += async delegate
                {
                    captured.IsCompleted = cb.IsChecked == true;
                    AccountConfig acc = FindAccount(captured.AccountId);
                    if (acc != null && acc.Provider == "GoogleOAuth")
                    {
                        await _google.ToggleTaskCompleteAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, captured);
                    }
                    else if (acc != null && acc.Provider == "MicrosoftGraph")
                    {
                        await _msGraph.ToggleTodoTaskAsync(acc, _storage.Data.Settings.MicrosoftClientId, captured);
                    }
                    await _storage.SaveAsync();
                    UpdateLiveTiles();
                    RenderTasksList();
                };
                sp.Children.Add(cb);
                sp.Children.Add(new TextBlock
                {
                    Text = (tk.Source ?? "Local").ToUpperInvariant(),
                    FontSize = 10,
                    Foreground = _palette.TextSecondaryBrush,
                    Margin = new Thickness(32, -2, 0, 0)
                });
                Grid.SetColumn(sp, 0);
                tGrid.Children.Add(sp);

                Button delTkBtn = new Button
                {
                    Content = "DEL",
                    FontSize = 10,
                    Background = _palette.SurfaceAltBrush,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 229, 20, 0)),
                    Padding = new Thickness(6, 4, 6, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 0, 0)
                };
                delTkBtn.Click += async delegate { await DeleteTaskItemAsync(captured); };
                Grid.SetColumn(delTkBtn, 1);
                tGrid.Children.Add(delTkBtn);

                row.Child = tGrid;
                AttachSwipeGesture(
                    row,
                    async delegate { await DeleteTaskItemAsync(captured); },
                    async delegate { await ToggleTaskItemAsync(captured, !captured.IsCompleted); }
                );
                TasksListPanel.Children.Add(row);
            }
            if (list.Count > tCount)
            {
                Button moreT = new Button { Content = "SHOW MORE (" + (list.Count - tCount) + " MORE)", Background = _palette.SurfaceBrush, Foreground = _palette.AccentBrush, BorderBrush = _palette.BorderBrush, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 12), Padding = new Thickness(10) };
                moreT.Click += delegate { _tasksRenderLimit += 60; RenderTasksList(); };
                TasksListPanel.Children.Add(moreT);
            }
        }

        // ==================== FILES HUB (GOOGLE DRIVE & ONEDRIVE FILE MANAGER) ====================
        private AccountConfig GetPreferredDriveAccount(string providerHint = "")
        {
            if (!string.IsNullOrWhiteSpace(providerHint))
            {
                AccountConfig hinted = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == providerHint);
                if (hinted != null) return hinted;
            }
            AccountConfig gAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "GoogleOAuth");
            if (gAcc != null) return gAcc;
            return _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "MicrosoftGraph");
        }

        private async void DriveSyncBtn_Click(object sender, RoutedEventArgs e)
        {
            await RefreshOneDriveFolderAsync();
        }

        private void DriveNewFolderToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            NewFolderForm.Visibility = (NewFolderForm.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;
        }

        private static readonly string[,] DriveFilters = new string[,]
        {
            { "ALL FILES", "ALL" },
            { "MY DRIVE", "ROOT" },
            { "DOCS", "DOCS" },
            { "SHEETS", "SHEETS" },
            { "SLIDES", "SLIDES" },
            { "SHARED", "SHARED" }
        };

        private void RebuildDriveFilterStrip()
        {
            if (DriveFilterStrip == null) return;
            DriveFilterStrip.Children.Clear();
            for (int i = 0; i < DriveFilters.GetLength(0); i++)
            {
                string label = DriveFilters[i, 0];
                string mode = DriveFilters[i, 1];
                bool active = (_driveFilterMode == mode);
                Button btn = new Button
                {
                    Content = label,
                    FontSize = 11,
                    FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                    Padding = new Thickness(9, 4, 9, 4),
                    Margin = new Thickness(0, 0, 6, 0),
                    Background = active ? _palette.AccentBrush : _palette.SurfaceBrush,
                    Foreground = active ? new SolidColorBrush(Colors.White) : _palette.TextSecondaryBrush,
                    BorderBrush = _palette.AccentBrush,
                    BorderThickness = new Thickness(0, 0, 0, 2)
                };
                btn.Click += async delegate
                {
                    _driveFilterMode = mode;
                    _driveFolderIds.Clear();
                    _driveFolderNames.Clear();
                    _currentDriveFolderId = string.Empty;
                    _currentDrivePath = "DRIVE / " + label;
                    DriveSearchBox.Text = string.Empty;
                    RebuildDriveFilterStrip();
                    await RefreshOneDriveFolderAsync();
                };
                DriveFilterStrip.Children.Add(btn);
            }
        }

        private async void DriveSearchBtn_Click(object sender, RoutedEventArgs e)
        {
            string q = (DriveSearchBox.Text ?? string.Empty).Trim();
            AccountConfig gAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "GoogleOAuth");
            if (gAcc != null)
            {
                ShowStatus(string.IsNullOrWhiteSpace(q) ? "Loading Google Drive..." : ("Searching Drive for '" + q + "'..."), true);
                List<OneDriveItem> items = await _google.FetchDriveItemsAsync(gAcc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, _currentDriveFolderId, q, _driveFilterMode);
                _lastDriveError = _google.LastError ?? string.Empty;
                _storage.Data.DriveItems = items;
                DrivePathText.Text = string.IsNullOrWhiteSpace(q) ? _currentDrivePath : ("SEARCH: " + q.ToUpperInvariant());
                RenderDriveList();
                ShowStatus(string.IsNullOrEmpty(_lastDriveError) ? ("Found " + items.Count + " Drive items.") : _lastDriveError, false);
            }
            else
            {
                RenderDriveList();
            }
        }

        private async void CreateFolderBtn_Click(object sender, RoutedEventArgs e)
        {
            AccountConfig acc = GetPreferredDriveAccount();
            if (acc == null)
            {
                ShowStatus("Connect a Google or Microsoft account first.", false);
                return;
            }
            string name = (NewFolderNameBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ShowStatus("Enter a folder name.", false);
                return;
            }
            ShowStatus("Creating folder...", true);
            string err = acc.Provider == "GoogleOAuth"
                ? await _google.CreateDriveFolderAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, _currentDriveFolderId, name)
                : await _msGraph.CreateOneDriveFolderAsync(acc, _storage.Data.Settings.MicrosoftClientId, _currentDriveFolderId, name);
            if (string.IsNullOrEmpty(err))
            {
                NewFolderNameBox.Text = string.Empty;
                NewFolderForm.Visibility = Visibility.Collapsed;
                await RefreshOneDriveFolderAsync();
            }
            else
            {
                ShowStatus(err, false);
            }
        }

        private async void DriveUploadBtn_Click(object sender, RoutedEventArgs e)
        {
            AccountConfig acc = GetPreferredDriveAccount();
            if (acc == null)
            {
                ShowStatus("Connect a Google or Microsoft account first to upload files.", false);
                return;
            }
            try
            {
                FileOpenPicker picker = new FileOpenPicker();
                picker.ViewMode = PickerViewMode.Thumbnail;
                picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
                picker.FileTypeFilter.Add("*");
                StorageFile file = await picker.PickSingleFileAsync();
                if (file == null) return;

                ShowStatus("Uploading " + file.Name + "...", true);
                IBuffer buf = await FileIO.ReadBufferAsync(file);
                byte[] bytes = buf.ToArray();
                string mime = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
                string err = acc.Provider == "GoogleOAuth"
                    ? await _google.UploadFileToDriveAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, _currentDriveFolderId, file.Name, mime, bytes)
                    : await _msGraph.UploadFileToOneDriveAsync(acc, _storage.Data.Settings.MicrosoftClientId, _currentDriveFolderId, file.Name, bytes);
                if (string.IsNullOrEmpty(err))
                {
                    Log("[OK] Uploaded: " + file.Name + " (" + bytes.Length + " bytes)");
                    await RefreshOneDriveFolderAsync();
                    ShowStatus("Uploaded " + file.Name + "!", false);
                }
                else
                {
                    Log("[ERR] Upload: " + err);
                    ShowStatus(err, false);
                }
            }
            catch (Exception ex)
            {
                ShowStatus("Upload failed: " + ex.Message, false);
            }
        }

        private async void DriveUpBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_driveFolderIds.Count > 0)
            {
                _currentDriveFolderId = _driveFolderIds.Pop();
                _currentDrivePath = _driveFolderNames.Count > 0 ? _driveFolderNames.Pop() : "DRIVE / ROOT";
            }
            else
            {
                _currentDriveFolderId = string.Empty;
                _currentDrivePath = "DRIVE / ROOT";
            }
            await RefreshOneDriveFolderAsync();
        }

        private async Task RefreshOneDriveFolderAsync()
        {
            AccountConfig acc = GetPreferredDriveAccount();
            if (acc == null) return;
            ShowStatus("Loading Drive...", true);
            List<OneDriveItem> items = acc.Provider == "GoogleOAuth"
                ? await _google.FetchDriveItemsAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, _currentDriveFolderId, string.Empty, _driveFilterMode)
                : await _msGraph.FetchOneDriveItemsAsync(acc, _storage.Data.Settings.MicrosoftClientId, _currentDriveFolderId);
            _lastDriveError = acc.Provider == "GoogleOAuth" ? (_google.LastError ?? string.Empty) : string.Empty;
            _storage.Data.DriveItems = items;
            await _storage.SaveAsync();
            DrivePathText.Text = _currentDrivePath;
            DriveUpBtn.Visibility = _driveFolderIds.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateLiveTiles();
            RenderDriveList();
            ShowStatus(string.IsNullOrEmpty(_lastDriveError) ? ("Loaded " + items.Count + " Drive items.") : _lastDriveError, false);
        }

        private async Task OpenDriveFolderAsync(OneDriveItem folder)
        {
            _driveFolderIds.Push(_currentDriveFolderId);
            _driveFolderNames.Push(_currentDrivePath);
            _currentDriveFolderId = folder.Id;
            _currentDrivePath = _currentDrivePath + " / " + folder.Name.ToUpperInvariant();
            await RefreshOneDriveFolderAsync();
        }

        private async Task DeleteDriveItemAsync(OneDriveItem item)
        {
            if (item == null) return;
            if (_storage.Data.Settings.ConfirmBeforeDelete)
            {
                MessageDialog dlg = new MessageDialog("Move '" + item.Name + "' to Trash?", "Delete File");
                dlg.Commands.Add(new UICommand("Delete"));
                dlg.Commands.Add(new UICommand("Cancel"));
                IUICommand res = await dlg.ShowAsync();
                if (res == null || res.Label != "Delete") return;
            }
            AccountConfig acc = FindAccount(item.AccountId);
            if (acc == null) acc = GetPreferredDriveAccount(item.Provider);
            if (acc != null)
            {
                if (acc.Provider == "GoogleOAuth")
                    await _google.TrashDriveFileAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, item.Id);
                else if (acc.Provider == "MicrosoftGraph")
                    await _msGraph.DeleteOneDriveItemAsync(acc, _storage.Data.Settings.MicrosoftClientId, item.Id);
            }
            _storage.Data.DriveItems.Remove(item);
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderDriveList();
            ShowStatus("Moved '" + item.Name + "' to Trash.", false);
        }

        private void RenderDriveList()
        {
            DriveListPanel.Children.Clear();
            if (string.IsNullOrWhiteSpace(DriveSearchBox.Text))
            {
                DrivePathText.Text = _currentDrivePath;
            }
            DriveUpBtn.Visibility = _driveFolderIds.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            AccountConfig acc = GetPreferredDriveAccount();
            if (acc == null)
            {
                DriveListPanel.Children.Add(new TextBlock
                {
                    Text = "Connect a Google OAuth or Microsoft Entra ID account to browse Google Drive & OneDrive files, upload photos, and export Docs/Office files.",
                    FontSize = 13,
                    Foreground = _palette.TextSecondaryBrush,
                    Margin = new Thickness(2, 16, 2, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            if (!string.IsNullOrEmpty(_lastDriveError))
            {
                Border errCard = new Border
                {
                    Background = _palette.SurfaceBrush,
                    BorderBrush = new SolidColorBrush(Color.FromArgb(255, 229, 20, 0)),
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(12),
                    Margin = new Thickness(0, 6, 0, 10)
                };
                StackPanel esp = new StackPanel();
                esp.Children.Add(new TextBlock { Text = "GOOGLE DRIVE PERMISSION / API ERROR", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(255, 229, 20, 0)), CharacterSpacing = 80 });
                esp.Children.Add(new TextBlock { Text = _lastDriveError, FontSize = 12, Foreground = _palette.TextPrimaryBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) });
                esp.Children.Add(new TextBlock { Text = "Fix: 1) Enable 'Google Drive API' in Google Cloud Console. 2) Remove your Google account in Settings and sign in again to grant Drive access.", FontSize = 12, Foreground = _palette.TextSecondaryBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
                Button reauthBtn = new Button { Content = "OPEN SETTINGS TO RE-AUTHORIZE", Background = _palette.AccentBrush, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 8, 10, 8) };
                reauthBtn.Click += delegate { PopulateSettingsUi(); MainPivot.SelectedIndex = 7; };
                esp.Children.Add(reauthBtn);
                errCard.Child = esp;
                DriveListPanel.Children.Add(errCard);
            }

            if (_storage.Data.DriveItems.Count == 0)
            {
                if (string.IsNullOrEmpty(_lastDriveError))
                {
                    DriveListPanel.Children.Add(new TextBlock
                    {
                        Text = "No files found in this view. Tap sync in the bottom bar or switch tabs above (ALL FILES / MY DRIVE / DOCS / SHARED).",
                        FontSize = 13,
                        Foreground = _palette.TextSecondaryBrush,
                        Margin = new Thickness(2, 16, 2, 0),
                        TextWrapping = TextWrapping.Wrap
                    });
                }
                return;
            }

            string qFilter = (acc.Provider == "MicrosoftGraph" && !string.IsNullOrWhiteSpace(DriveSearchBox.Text))
                ? DriveSearchBox.Text.Trim().ToLowerInvariant()
                : string.Empty;

            List<OneDriveItem> visibleDrive = string.IsNullOrEmpty(qFilter)
                ? _storage.Data.DriveItems
                : _storage.Data.DriveItems.Where(x => (x.Name ?? string.Empty).ToLowerInvariant().Contains(qFilter)).ToList();
            int dCount = Math.Min(visibleDrive.Count, _driveRenderLimit);
            for (int i = 0; i < dCount; i++)
            {
                OneDriveItem it = visibleDrive[i];

                Border row = new Border
                {
                    Background = _palette.BackgroundBrush,
                    BorderBrush = _palette.BorderBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(0, 8, 0, 8)
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border iconTile = new Border
                {
                    Width = 38,
                    Height = 38,
                    Background = it.IsFolder ? new SolidColorBrush(Color.FromArgb(255, 0, 120, 215)) : _palette.SurfaceAltBrush,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };
                iconTile.Child = new TextBlock
                {
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Text = it.IsFolder ? "\uE8B7" : "\uE8A5",
                    FontSize = 16,
                    Foreground = new SolidColorBrush(Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(iconTile, 0);
                g.Children.Add(iconTile);

                StackPanel info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock { Text = it.Name, FontSize = 15, FontWeight = FontWeights.Light, Foreground = _palette.TextPrimaryBrush, TextTrimming = TextTrimming.CharacterEllipsis });
                string sub = it.SizeText + (string.IsNullOrWhiteSpace(it.ModifiedText) ? string.Empty : ("  |  " + it.ModifiedText));
                info.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = _palette.TextSecondaryBrush });
                Grid.SetColumn(info, 1);
                g.Children.Add(info);

                StackPanel acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                OneDriveItem captured = it;

                if (it.IsFolder)
                {
                    Button openBtn = new Button { Content = "OPEN", FontSize = 11, Background = _palette.AccentBrush, Foreground = new SolidColorBrush(Colors.White), BorderThickness = new Thickness(0), Padding = new Thickness(10, 6, 10, 6) };
                    openBtn.Click += async delegate { await OpenDriveFolderAsync(captured); };
                    acts.Children.Add(openBtn);
                }
                else
                {
                    string mime = it.MimeType ?? string.Empty;
                    string lower = (it.Name ?? string.Empty).ToLowerInvariant();
                    bool isGoogleWorkspaceDoc = mime.StartsWith("application/vnd.google-apps.");
                    bool isOffice = lower.EndsWith(".docx") || lower.EndsWith(".xlsx") || lower.EndsWith(".pptx") || lower.EndsWith(".doc") || lower.EndsWith(".xls") || lower.EndsWith(".ppt");

                    if (isGoogleWorkspaceDoc || isOffice)
                    {
                        Button pdfBtn = new Button { Content = "PDF", FontSize = 11, Background = new SolidColorBrush(Colors.Transparent), Foreground = _palette.TextPrimaryBrush, BorderBrush = _palette.TextPrimaryBrush, BorderThickness = new Thickness(2), Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 4, 0) };
                        pdfBtn.Click += async delegate { await DownloadOneDriveItemAsync(captured, true, false); };
                        acts.Children.Add(pdfBtn);
                    }

                    Button openBtn = new Button { Content = "OPEN", FontSize = 11, Background = _palette.SurfaceAltBrush, Foreground = _palette.TextPrimaryBrush, BorderBrush = _palette.AccentBrush, BorderThickness = new Thickness(1), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 4, 0) };
                    openBtn.Click += async delegate { await DownloadOneDriveItemAsync(captured, false, true); };
                    acts.Children.Add(openBtn);

                    Button dlBtn = new Button { Content = "SAVE", FontSize = 11, Background = _palette.AccentBrush, Foreground = new SolidColorBrush(Colors.White), BorderThickness = new Thickness(0), Padding = new Thickness(8, 6, 8, 6) };
                    dlBtn.Click += async delegate { await DownloadOneDriveItemAsync(captured, false, false); };
                    acts.Children.Add(dlBtn);
                }

                Grid.SetColumn(acts, 2);
                g.Children.Add(acts);

                row.Child = g;
                AttachSwipeGesture(
                    row,
                    async delegate { await DeleteDriveItemAsync(captured); },
                    async delegate
                    {
                        if (captured.IsFolder) await OpenDriveFolderAsync(captured);
                        else await DownloadOneDriveItemAsync(captured, false, false);
                    }
                );
                DriveListPanel.Children.Add(row);
            }
            if (visibleDrive.Count > dCount)
            {
                Button moreD = new Button { Content = "SHOW MORE (" + (visibleDrive.Count - dCount) + " MORE)", Background = _palette.SurfaceBrush, Foreground = _palette.AccentBrush, BorderBrush = _palette.BorderBrush, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 12), Padding = new Thickness(10) };
                moreD.Click += delegate { _driveRenderLimit += 50; RenderDriveList(); };
                DriveListPanel.Children.Add(moreD);
            }
        }

        private async Task DownloadOneDriveItemAsync(OneDriveItem item, bool asPdf, bool openInline = false)
        {
            AccountConfig acc = FindAccount(item.AccountId);
            if (acc == null) acc = GetPreferredDriveAccount(item.Provider);
            if (acc == null) return;

            string outName = item.Name ?? "file";
            string exportMime = string.Empty;
            string mime = item.MimeType ?? string.Empty;

            if (acc.Provider == "GoogleOAuth")
            {
                if (mime == "application/vnd.google-apps.document")
                {
                    exportMime = asPdf ? "application/pdf" : "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
                    outName = Path.GetFileNameWithoutExtension(outName) + (asPdf ? ".pdf" : ".docx");
                }
                else if (mime == "application/vnd.google-apps.spreadsheet")
                {
                    exportMime = asPdf ? "application/pdf" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
                    outName = Path.GetFileNameWithoutExtension(outName) + (asPdf ? ".pdf" : ".xlsx");
                }
                else if (mime == "application/vnd.google-apps.presentation")
                {
                    exportMime = asPdf ? "application/pdf" : "application/vnd.openxmlformats-officedocument.presentationml.presentation";
                    outName = Path.GetFileNameWithoutExtension(outName) + (asPdf ? ".pdf" : ".pptx");
                }
                else if (mime.StartsWith("application/vnd.google-apps."))
                {
                    exportMime = "application/pdf";
                    outName = Path.GetFileNameWithoutExtension(outName) + ".pdf";
                }
            }
            else if (asPdf)
            {
                outName = Path.GetFileNameWithoutExtension(outName) + ".pdf";
            }

            ShowStatus("Downloading " + outName + "...", true);
            byte[] data = acc.Provider == "GoogleOAuth"
                ? await _google.DownloadDriveFileAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, item.Id, exportMime)
                : await _msGraph.DownloadOneDriveFileAsync(acc, _storage.Data.Settings.MicrosoftClientId, item.Id, asPdf);

            if (data == null || data.Length == 0)
            {
                ShowStatus("Download failed for " + outName + ".", false);
                return;
            }

            try
            {
                if (openInline)
                {
                    StorageFile tmp = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(outName, CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteBytesAsync(tmp, data);
                    await Launcher.LaunchFileAsync(tmp);
                    ShowStatus("Opened " + outName + ".", false);
                    return;
                }

                string ext = Path.GetExtension(outName);
                if (string.IsNullOrWhiteSpace(ext)) ext = ".bin";
                FileSavePicker savePicker = new FileSavePicker();
                savePicker.SuggestedStartLocation = PickerLocationId.Downloads;
                savePicker.SuggestedFileName = Path.GetFileNameWithoutExtension(outName);
                savePicker.FileTypeChoices.Add("File", new List<string>() { ext });
                StorageFile target = await savePicker.PickSaveFileAsync();
                if (target != null)
                {
                    await FileIO.WriteBytesAsync(target, data);
                    Log("[OK] Saved file: " + target.Name);
                    ShowStatus("Saved " + target.Name + " to your Lumia!", false);
                }
                else
                {
                    ShowStatus("Download canceled.", false);
                }
            }
            catch (Exception ex)
            {
                ShowStatus("Save failed: " + ex.Message, false);
            }
        }

        // ==================== NOTES HUB (GOOGLE DRIVE NOTES, ONENOTE & LOCAL) ====================
        private void ToggleNewNoteBtn_Click(object sender, RoutedEventArgs e)
        {
            NewNoteForm.Visibility = (NewNoteForm.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void SaveNoteBtn_Click(object sender, RoutedEventArgs e)
        {
            string title = (NoteTitleBox.Text ?? string.Empty).Trim();
            string body = (NoteBodyBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body))
            {
                ShowStatus("Enter a note title or text.", false);
                return;
            }
            if (string.IsNullOrWhiteSpace(title)) title = "Metro Note";

            AccountConfig gAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "GoogleOAuth");
            AccountConfig msAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "MicrosoftGraph");
            if (gAcc != null)
            {
                ShowStatus("Saving note to Google Drive...", true);
                string err = await _google.CreateGoogleNoteAsync(gAcc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, title, body);
                if (string.IsNullOrEmpty(err))
                {
                    NoteTitleBox.Text = string.Empty;
                    NoteBodyBox.Text = string.Empty;
                    NewNoteForm.Visibility = Visibility.Collapsed;
                    Log("[OK] Saved Google Note: " + title);
                    await SyncAllAsync(false);
                    ShowStatus("Note saved to Google Drive!", false);
                    return;
                }
                ShowStatus(err, false);
            }
            else if (msAcc != null)
            {
                ShowStatus("Saving note to OneNote...", true);
                string err = await _msGraph.CreateOneNotePageAsync(msAcc, _storage.Data.Settings.MicrosoftClientId, title, body);
                if (string.IsNullOrEmpty(err))
                {
                    NoteTitleBox.Text = string.Empty;
                    NoteBodyBox.Text = string.Empty;
                    NewNoteForm.Visibility = Visibility.Collapsed;
                    Log("[OK] Saved OneNote page: " + title);
                    await SyncAllAsync(false);
                    ShowStatus("Note saved to OneNote!", false);
                    return;
                }
                ShowStatus(err, false);
            }
            else
            {
                _storage.Data.Notes.Insert(0, new NoteItem
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Title = title,
                    SectionName = "Local Notes",
                    ModifiedText = DateTime.Now.ToString("MMM d, h:mm tt"),
                    ContentText = body,
                    Source = "Local"
                });
                NoteTitleBox.Text = string.Empty;
                NoteBodyBox.Text = string.Empty;
                NewNoteForm.Visibility = Visibility.Collapsed;
                await _storage.SaveAsync();
                UpdateLiveTiles();
                RenderNotesList();
                ShowStatus("Note saved locally on Lumia.", false);
            }
        }

        private async Task DeleteNoteItemAsync(NoteItem n)
        {
            if (n == null) return;
            if (_storage.Data.Settings.ConfirmBeforeDelete)
            {
                MessageDialog dlg = new MessageDialog("Delete note '" + n.Title + "'?", "Delete Note");
                dlg.Commands.Add(new UICommand("Delete"));
                dlg.Commands.Add(new UICommand("Cancel"));
                IUICommand res = await dlg.ShowAsync();
                if (res == null || res.Label != "Delete") return;
            }
            AccountConfig acc = FindAccount(n.AccountId);
            if (n.Source == "Google Drive" || n.Source == "Google Notes")
            {
                if (acc == null) acc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "GoogleOAuth");
                if (acc != null) await _google.TrashDriveFileAsync(acc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, n.Id);
            }
            else if (n.Source != "Local")
            {
                if (acc == null) acc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "MicrosoftGraph");
                if (acc != null) await _msGraph.DeleteOneNotePageAsync(acc, _storage.Data.Settings.MicrosoftClientId, n.Id);
            }
            _storage.Data.Notes.Remove(n);
            await _storage.SaveAsync();
            UpdateLiveTiles();
            RenderNotesList();
            ShowStatus("Note deleted.", false);
        }

        private void RenderNotesList()
        {
            NotesListPanel.Children.Clear();
            if (_storage.Data.Notes.Count == 0)
            {
                NotesListPanel.Children.Add(new TextBlock
                {
                    Text = "No notes yet. Tap + NEW NOTE above to save cloud notes to Google Drive, OneNote, or locally.",
                    FontSize = 13,
                    Foreground = _palette.TextSecondaryBrush,
                    Margin = new Thickness(2, 16, 2, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            int nCount = Math.Min(_storage.Data.Notes.Count, _notesRenderLimit);
            for (int i = 0; i < nCount; i++)
            {
                NoteItem n = _storage.Data.Notes[i];
                Border row = new Border
                {
                    Background = _palette.SurfaceBrush,
                    BorderBrush = new SolidColorBrush(Color.FromArgb(255, 119, 25, 170)),
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                Button tapBtn = new Button
                {
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(12, 10, 12, 10)
                };

                StackPanel sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = n.Title, FontSize = 16, FontWeight = FontWeights.Light, Foreground = _palette.TextPrimaryBrush, TextWrapping = TextWrapping.Wrap });
                sp.Children.Add(new TextBlock { Text = (n.SectionName ?? "Notes") + "  |  " + (n.ModifiedText ?? string.Empty) + "  |  " + (n.Source ?? "Cloud"), FontSize = 11, Foreground = _palette.TextSecondaryBrush, Margin = new Thickness(0, 3, 0, 0) });

                tapBtn.Content = sp;
                NoteItem captured = n;
                tapBtn.Click += async delegate { await OpenNoteReaderAsync(captured); };

                row.Child = tapBtn;
                AttachSwipeGesture(
                    row,
                    async delegate { await DeleteNoteItemAsync(captured); },
                    delegate { CopyTextToClipboard(captured.Title + "\n\n" + (captured.ContentText ?? string.Empty), "Note copied to clipboard."); }
                );
                NotesListPanel.Children.Add(row);
            }
            if (_storage.Data.Notes.Count > nCount)
            {
                Button moreN = new Button { Content = "SHOW MORE (" + (_storage.Data.Notes.Count - nCount) + " MORE)", Background = _palette.SurfaceBrush, Foreground = _palette.AccentBrush, BorderBrush = _palette.BorderBrush, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 12), Padding = new Thickness(10) };
                moreN.Click += delegate { _notesRenderLimit += 50; RenderNotesList(); };
                NotesListPanel.Children.Add(moreN);
            }
        }

        private async Task OpenNoteReaderAsync(NoteItem note)
        {
            NoteReaderTitleText.Text = note.Title;
            NoteReaderMetaText.Text = (note.SectionName ?? "Notes") + "  |  " + (note.ModifiedText ?? string.Empty) + "  |  " + (note.Source ?? "Cloud");
            NoteReaderOverlay.Visibility = Visibility.Visible;

            if (note.Source == "Local" || !string.IsNullOrWhiteSpace(note.ContentText))
            {
                NoteReaderBodyText.Text = string.IsNullOrWhiteSpace(note.ContentText) ? "(Empty note)" : note.ContentText;
                return;
            }

            if (note.Source == "Google Drive" || note.Source == "Google Notes")
            {
                AccountConfig gAcc = FindAccount(note.AccountId);
                if (gAcc == null) gAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "GoogleOAuth");
                if (gAcc == null)
                {
                    NoteReaderBodyText.Text = "Google account not connected.";
                    return;
                }
                NoteReaderBodyText.Text = "Loading Google Note...";
                string content = await _google.FetchGoogleNoteContentAsync(gAcc, _storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, note.Id);
                note.ContentText = content;
                NoteReaderBodyText.Text = string.IsNullOrWhiteSpace(content) ? "(Empty note)" : content;
                await _storage.SaveAsync();
                return;
            }

            AccountConfig msAcc = FindAccount(note.AccountId);
            if (msAcc == null) msAcc = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "MicrosoftGraph");
            if (msAcc == null)
            {
                NoteReaderBodyText.Text = "Microsoft account not connected.";
                return;
            }

            NoteReaderBodyText.Text = "Loading OneNote page...";
            string msContent = await _msGraph.FetchOneNotePageContentAsync(msAcc, _storage.Data.Settings.MicrosoftClientId, note.Id);
            note.ContentText = msContent;
            NoteReaderBodyText.Text = msContent;
            await _storage.SaveAsync();
        }

        private void NoteReaderBackBtn_Click(object sender, RoutedEventArgs e)
        {
            NoteReaderOverlay.Visibility = Visibility.Collapsed;
        }

        // ==================== SETTINGS & ACCOUNT WIZARD ====================
        private void PopulateSettingsUi()
        {
            _isPopulatingSettings = true;
            try
            {
            WorkspaceSettings s = _storage.Data.Settings;
            GoogleClientIdBox.Text = s.GoogleClientId ?? string.Empty;
            GoogleClientSecretBox.Password = s.GoogleClientSecret ?? string.Empty;
            MsClientIdBox.Text = s.MicrosoftClientId ?? string.Empty;

            SelectComboByText(ThemeCombo, s.Theme);
            SelectComboByText(SyncDaysCombo, s.DefaultSyncDays <= 0 ? "ALL (No Limit)" : s.DefaultSyncDays.ToString());
            SelectComboByText(MaxMsgCombo, s.DefaultMaxMessages <= 0 ? "ALL (No Limit)" : s.DefaultMaxMessages.ToString());
            SelectComboByText(AutoRefreshCombo, s.AutoRefreshMinutes == 0 ? "0 (Manual)" : s.AutoRefreshMinutes.ToString());
            SelectComboByText(FontSizeCombo, s.FontSize);

            AutoImagesToggle.IsOn = s.AutoLoadRemoteImages;
            SnippetsToggle.IsOn = s.ShowSnippets;
            CompactToggle.IsOn = s.CompactList;
            MarkReadToggle.IsOn = s.MarkReadOnOpen;
            ConfirmDeleteToggle.IsOn = s.ConfirmBeforeDelete;
            LiveTilesToggle.IsOn = s.EnableLiveTiles;
            ToastsToggle.IsOn = s.EnableToastNotifications;
            DefaultSignatureBox.Text = s.DefaultSignature ?? string.Empty;

            RenderSettingsAccountsList();
            }
            finally
            {
                _isPopulatingSettings = false;
            }
        }

        private void RenderSettingsAccountsList()
        {
            SettingsAccountsList.Children.Clear();
            if (_storage.Data.Accounts.Count == 0)
            {
                SettingsAccountsList.Children.Add(new TextBlock { Text = "No accounts added yet.", FontSize = 12, Foreground = _palette.TextSecondaryBrush, Margin = new Thickness(0, 0, 0, 4) });
                return;
            }
            for (int i = 0; i < _storage.Data.Accounts.Count; i++)
            {
                AccountConfig acc = _storage.Data.Accounts[i];
                Border b = new Border
                {
                    Background = _palette.SurfaceAltBrush,
                    BorderBrush = _palette.AccentBrush,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 6)
                };
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                StackPanel sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = acc.Email, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = _palette.TextPrimaryBrush });
                sp.Children.Add(new TextBlock { Text = acc.Provider + " (" + acc.Protocol + ")", FontSize = 11, Foreground = _palette.TextSecondaryBrush });
                Grid.SetColumn(sp, 0);
                g.Children.Add(sp);

                StackPanel btnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                AccountConfig captured = acc;
                if (acc.Provider == "GoogleOAuth" || acc.Provider == "MicrosoftGraph")
                {
                    Button reauthBtn = new Button { Content = "RE-AUTH", FontSize = 11, Background = _palette.AccentBrush, Foreground = new SolidColorBrush(Colors.White), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 6, 0) };
                    reauthBtn.Click += delegate { OpenAccountWizard(); };
                    btnRow.Children.Add(reauthBtn);
                }
                Button remBtn = new Button { Content = "REMOVE", FontSize = 11, Background = new SolidColorBrush(Color.FromArgb(255, 229, 20, 0)), Foreground = new SolidColorBrush(Colors.White), Padding = new Thickness(8, 5, 8, 5) };
                remBtn.Click += async delegate
                {
                    _storage.Data.Accounts.Remove(captured);
                    _storage.Data.Messages.RemoveAll(m => m.AccountId == captured.Id);
                    _storage.Data.Contacts.RemoveAll(c => c.AccountId == captured.Id);
                    _storage.Data.Events.RemoveAll(ev => ev.AccountId == captured.Id);
                    _storage.Data.Tasks.RemoveAll(tk => tk.AccountId == captured.Id);
                    _storage.Data.DriveItems.RemoveAll(dr => dr.AccountId == captured.Id);
                    _storage.Data.Notes.RemoveAll(nt => nt.AccountId == captured.Id);
                    await _storage.SaveAsync(true);
                    RebuildAccountFilters();
                    RenderAllHubs();
                    ShowStatus("Account removed.", false);
                };
                btnRow.Children.Add(remBtn);
                Grid.SetColumn(btnRow, 1);
                g.Children.Add(btnRow);

                b.Child = g;
                SettingsAccountsList.Children.Add(b);
            }
        }

        private async void SaveOAuthBtn_Click(object sender, RoutedEventArgs e)
        {
            _storage.Data.Settings.GoogleClientId = (GoogleClientIdBox.Text ?? string.Empty).Trim();
            _storage.Data.Settings.GoogleClientSecret = (GoogleClientSecretBox.Password ?? string.Empty).Trim();
            _storage.Data.Settings.MicrosoftClientId = (MsClientIdBox.Text ?? string.Empty).Trim();
            await _storage.SaveAsync();
            Log("[AUTH] OAuth credentials saved locally in LocalFolder.");
            ShowStatus("OAuth credentials saved locally on Lumia.", false);
        }

        private async void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_palette == null || _isPopulatingSettings) return;
            ComboBoxItem item = ThemeCombo.SelectedItem as ComboBoxItem;
            if (item == null) return;
            _storage.Data.Settings.Theme = item.Content.ToString();
            ApplyTheme();
            RebuildAccountFilters();
            RebuildFolderStrip();
            RenderAllHubs();
            await _storage.SaveAsync();
        }

        private async void AccentSwatch_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn == null || btn.Tag == null) return;
            _storage.Data.Settings.AccentHex = btn.Tag.ToString();
            ApplyTheme();
            RebuildAccountFilters();
            RebuildFolderStrip();
            RenderAllHubs();
            await _storage.SaveAsync();
        }

        private async void SavePrefsBtn_Click(object sender, RoutedEventArgs e)
        {
            WorkspaceSettings s = _storage.Data.Settings;
            int n;
            string sdText = GetComboText(SyncDaysCombo);
            s.DefaultSyncDays = sdText.StartsWith("ALL") ? 0 : (int.TryParse(sdText, out n) ? n : 0);
            string mmText = GetComboText(MaxMsgCombo);
            s.DefaultMaxMessages = mmText.StartsWith("ALL") ? 0 : (int.TryParse(mmText, out n) ? n : 0);
            string ar = GetComboText(AutoRefreshCombo);
            s.AutoRefreshMinutes = ar.StartsWith("0") ? 0 : (int.TryParse(ar, out n) ? n : 15);
            s.FontSize = GetComboText(FontSizeCombo);
            s.AutoLoadRemoteImages = AutoImagesToggle.IsOn;
            s.ShowSnippets = SnippetsToggle.IsOn;
            s.CompactList = CompactToggle.IsOn;
            s.MarkReadOnOpen = MarkReadToggle.IsOn;
            s.ConfirmBeforeDelete = ConfirmDeleteToggle.IsOn;
            s.EnableLiveTiles = LiveTilesToggle.IsOn;
            s.EnableToastNotifications = ToastsToggle.IsOn;
            s.DefaultSignature = DefaultSignatureBox.Text ?? string.Empty;

            await _storage.SaveAsync();
            SetupAutoRefreshTimer();
            LiveTileService.UpdateTileAndBadge(_storage.Data);
            RenderMailList();
            ShowStatus("Preferences saved.", false);
        }

        private async void ClearCacheBtn_Click(object sender, RoutedEventArgs e)
        {
            await _storage.ClearCachedContentAsync();
            await UpdateCacheSizeDisplayAsync();
            RenderAllHubs();
            Log("[CACHE] Local cache cleared.");
            ShowStatus("Local cache cleared.", false);
        }

        private void CopyLogBtn_Click(object sender, RoutedEventArgs e)
        {
            CopyToClipboard(string.Join("\r\n", _diagLog));
            ShowStatus("Sync console log copied to clipboard.", false);
        }

        private async Task UpdateCacheSizeDisplayAsync()
        {
            long bytes = await _storage.GetCacheSizeBytesAsync();
            double kb = bytes / 1024.0;
            CacheSizeText.Text = "LOCAL CACHE: " + kb.ToString("F1") + " KB";
        }

        // ==================== ADD ACCOUNT WIZARD ====================
        private void AddAccountBtn_Click(object sender, RoutedEventArgs e) { OpenAccountWizard(); }

        private void OpenAccountWizard()
        {
            AccProviderCombo.SelectedIndex = 0;
            GoogleAuthCodeBox.Text = string.Empty;
            MsDeviceCodeDisplay.Text = string.Empty;
            _pendingMsDeviceCode = string.Empty;
            AccEmailBox.Text = string.Empty;
            AccNameBox.Text = string.Empty;
            AccUserBox.Text = string.Empty;
            AccPassBox.Password = string.Empty;
            if (AccountBusyBar != null) AccountBusyBar.Visibility = Visibility.Collapsed;
            if (AccountStatusBanner != null) AccountStatusBanner.Visibility = Visibility.Collapsed;
            AccountOverlay.Visibility = Visibility.Visible;
            if (string.IsNullOrWhiteSpace(_storage.Data.Settings.GoogleClientId) || string.IsNullOrWhiteSpace(_storage.Data.Settings.GoogleClientSecret))
            {
                ShowStatus("Save your Google Client ID and Client Secret in Settings -> OAuth Credentials first.", false);
            }
        }

        private void AccCancelBtn_Click(object sender, RoutedEventArgs e) { AccountOverlay.Visibility = Visibility.Collapsed; }

        private void AccProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GoogleOAuthPanel == null || MsOAuthPanel == null || ImapPanel == null) return;
            ComboBoxItem item = AccProviderCombo.SelectedItem as ComboBoxItem;
            string tag = item != null ? (item.Tag as string) : "GoogleOAuth";

            GoogleOAuthPanel.Visibility = (tag == "GoogleOAuth") ? Visibility.Visible : Visibility.Collapsed;
            MsOAuthPanel.Visibility = (tag == "MicrosoftGraph") ? Visibility.Visible : Visibility.Collapsed;
            ImapPanel.Visibility = (tag != "GoogleOAuth" && tag != "MicrosoftGraph") ? Visibility.Visible : Visibility.Collapsed;

            if (ImapPanel.Visibility == Visibility.Visible)
            {
                AccountConfig tmp = new AccountConfig();
                ImapPopSmtpService.ApplyPreset(tmp, tag);
                AccInHostBox.Text = tmp.IncomingHost;
                AccInPortBox.Text = tmp.IncomingPort.ToString();
                AccInSslCheck.IsChecked = tmp.IncomingSsl;
                AccOutHostBox.Text = tmp.OutgoingHost;
                AccOutPortBox.Text = tmp.OutgoingPort.ToString();
                AccOutSslCheck.IsChecked = tmp.OutgoingSsl;
                AccOutStartTlsCheck.IsChecked = tmp.OutgoingStartTls;
            }
        }

        private void CopyGoogleAuthUrlBtn_Click(object sender, RoutedEventArgs e)
        {
            string cid = _storage.Data.Settings.GoogleClientId;
            if (string.IsNullOrWhiteSpace(cid))
            {
                ShowStatus("Save your Google Client ID & Secret in settings first.", false);
                return;
            }
            string url = GoogleWorkspaceService.BuildAuthUrl(cid);
            CopyToClipboard(url);
            ShowStatus("Google Sign-In link copied! Open it in Android Chrome, approve, and paste the redirected http://127.0.0.1/?code=... URL below.", false);
        }

        private async void OpenGoogleAuthUrlBtn_Click(object sender, RoutedEventArgs e)
        {
            string cid = _storage.Data.Settings.GoogleClientId;
            if (string.IsNullOrWhiteSpace(cid))
            {
                ShowStatus("Save your Google Client ID & Secret in settings first.", false);
                return;
            }
            string url = GoogleWorkspaceService.BuildAuthUrl(cid);
            try { await Launcher.LaunchUriAsync(new Uri(url)); } catch { }
        }

        private async void VerifyGoogleCodeBtn_Click(object sender, RoutedEventArgs e)
        {
            string rawInput = (GoogleAuthCodeBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(rawInput))
            {
                ShowStatus("Paste the redirected http://127.0.0.1/?code=... URL or authorization code first.", false);
                return;
            }
            if (rawInput.IndexOf("accounts.google.com/o/oauth2", StringComparison.OrdinalIgnoreCase) >= 0 && rawInput.IndexOf("code=", StringComparison.OrdinalIgnoreCase) < 0)
            {
                ShowStatus("That is the sign-in link, not the redirected URL. Open it in Chrome, approve access, then copy the http://127.0.0.1/?code=... address bar link.", false);
                return;
            }
            if (!IsInternetAvailable())
            {
                ShowStatus("No internet connection. Connect to Wi-Fi or cellular data and try again.", false);
                return;
            }

            VerifyGoogleCodeBtn.IsEnabled = false;
            try
            {
                ShowStatus("Exchanging Google OAuth authorization code...", true);
                GoogleTokenResult tok = await _google.ExchangeAuthCodeAsync(_storage.Data.Settings.GoogleClientId, _storage.Data.Settings.GoogleClientSecret, rawInput);
                if (!tok.Success)
                {
                    Log("[ERR] Google OAuth failed: " + tok.ErrorMessage);
                    ShowStatus(tok.ErrorMessage, false);
                    return;
                }

                ShowStatus("Connected! Fetching Google profile...", true);
                string email = await _google.FetchUserEmailAsync(tok.AccessToken);
                if (string.IsNullOrWhiteSpace(email)) email = "google.account@gmail.com";

                AccountConfig acc = new AccountConfig
                {
                    DisplayName = "Google",
                    Email = email,
                    Provider = "GoogleOAuth",
                    Protocol = "OAuth",
                    ColorHex = "#00ABA9",
                    AccessToken = tok.AccessToken,
                    RefreshToken = tok.RefreshToken,
                    TokenExpiryUtcTicks = DateTime.UtcNow.AddSeconds(tok.ExpiresInSeconds).Ticks
                };

                AccountConfig existingG = _storage.Data.Accounts.FirstOrDefault(a => a.Provider == "GoogleOAuth" && string.Equals(a.Email, email, StringComparison.OrdinalIgnoreCase));
                if (existingG != null)
                {
                    existingG.AccessToken = tok.AccessToken;
                    if (!string.IsNullOrEmpty(tok.RefreshToken)) existingG.RefreshToken = tok.RefreshToken;
                    existingG.TokenExpiryUtcTicks = DateTime.UtcNow.AddSeconds(tok.ExpiresInSeconds).Ticks;
                    existingG.Enabled = true;
                }
                else
                {
                    _storage.Data.Accounts.Add(acc);
                }
                await _storage.SaveAccountsOnlyAsync();
                AccountOverlay.Visibility = Visibility.Collapsed;
                if (AccountBusyBar != null) AccountBusyBar.Visibility = Visibility.Collapsed;
                if (AccountStatusBanner != null) AccountStatusBanner.Visibility = Visibility.Collapsed;
                RebuildAccountFilters();
                RenderSettingsAccountsList();
                MainPivot.SelectedIndex = 1;
                Log("[AUTH] Google OAuth connected: " + email);
                await SyncAllAsync(true);
            }
            catch (Exception ex)
            {
                Log("[ERR] Google OAuth exception: " + ex.Message);
                ShowStatus("Google sign-in error: " + ex.Message, false);
            }
            finally
            {
                VerifyGoogleCodeBtn.IsEnabled = true;
            }
        }

        private async void StartMsDeviceCodeBtn_Click(object sender, RoutedEventArgs e)
        {
            ShowStatus("Requesting Microsoft Entra Device Code...", true);
            MsDeviceCodeResult res = await _msGraph.StartDeviceCodeAsync(_storage.Data.Settings.MicrosoftClientId);
            if (!res.Success)
            {
                ShowStatus(res.ErrorMessage, false);
                return;
            }
            _pendingMsDeviceCode = res.DeviceCode;
            MsDeviceCodeDisplay.Text = "CODE: " + res.UserCode + "\nURL:  " + res.VerificationUri;
            CopyToClipboard(res.UserCode);
            ShowStatus("Code " + res.UserCode + " copied! Enter it at microsoft.com/devicelogin, then tap Step 2.", false);
        }

        private async void FinishMsDeviceBtn_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_pendingMsDeviceCode))
            {
                ShowStatus("Tap Step 1 to generate a Device Code first.", false);
                return;
            }
            ShowStatus("Verifying Microsoft sign-in...", true);
            MsTokenResult tok = await _msGraph.PollDeviceTokenAsync(_storage.Data.Settings.MicrosoftClientId, _pendingMsDeviceCode);
            if (!tok.Success)
            {
                ShowStatus(tok.ErrorMessage, false);
                return;
            }

            string email = await _msGraph.FetchUserEmailAsync(tok.AccessToken);
            if (string.IsNullOrWhiteSpace(email)) email = "microsoft.account@outlook.com";

            AccountConfig acc = new AccountConfig
            {
                DisplayName = "Microsoft",
                Email = email,
                Provider = "MicrosoftGraph",
                Protocol = "OAuth",
                ColorHex = "#0078D7",
                AccessToken = tok.AccessToken,
                RefreshToken = tok.RefreshToken,
                TokenExpiryUtcTicks = DateTime.UtcNow.AddSeconds(tok.ExpiresInSeconds).Ticks
            };

            _storage.Data.Accounts.Add(acc);
            await _storage.SaveAccountsOnlyAsync();
            AccountOverlay.Visibility = Visibility.Collapsed;
            RebuildAccountFilters();
            RenderSettingsAccountsList();
            MainPivot.SelectedIndex = 0;
            Log("[AUTH] Microsoft Entra Graph connected: " + email);
            await SyncAllAsync(true);
        }

        private AccountConfig BuildImapAccountFromForm()
        {
            ComboBoxItem item = AccProviderCombo.SelectedItem as ComboBoxItem;
            string tag = item != null ? (item.Tag as string) : "CustomImap";
            int inPort = 993;
            int outPort = 465;
            int.TryParse(AccInPortBox.Text, out inPort);
            int.TryParse(AccOutPortBox.Text, out outPort);

            AccountConfig acc = new AccountConfig();
            ImapPopSmtpService.ApplyPreset(acc, tag);
            acc.Email = (AccEmailBox.Text ?? string.Empty).Trim();
            acc.DisplayName = string.IsNullOrWhiteSpace(AccNameBox.Text) ? acc.Email : AccNameBox.Text.Trim();
            acc.Username = string.IsNullOrWhiteSpace(AccUserBox.Text) ? acc.Email : AccUserBox.Text.Trim();
            acc.Password = AccPassBox.Password ?? string.Empty;
            acc.IncomingHost = (AccInHostBox.Text ?? string.Empty).Trim();
            acc.IncomingPort = inPort > 0 ? inPort : 993;
            acc.IncomingSsl = AccInSslCheck.IsChecked == true;
            acc.OutgoingHost = (AccOutHostBox.Text ?? string.Empty).Trim();
            acc.OutgoingPort = outPort > 0 ? outPort : 465;
            acc.OutgoingSsl = AccOutSslCheck.IsChecked == true;
            acc.OutgoingStartTls = AccOutStartTlsCheck.IsChecked == true;
            return acc;
        }

        private async void TestImapBtn_Click(object sender, RoutedEventArgs e)
        {
            AccountConfig acc = BuildImapAccountFromForm();
            if (string.IsNullOrWhiteSpace(acc.Email) || string.IsNullOrWhiteSpace(acc.IncomingHost))
            {
                ShowStatus("Enter Email and Incoming Host first.", false);
                return;
            }
            ShowStatus("Testing " + acc.Protocol + " connection to " + acc.IncomingHost + "...", true);
            string err = await _imap.TestConnectionAsync(acc);
            if (string.IsNullOrEmpty(err)) ShowStatus("Connection succeeded! Tap SAVE ACCOUNT.", false);
            else ShowStatus(err, false);
        }

        private async void SaveImapBtn_Click(object sender, RoutedEventArgs e)
        {
            AccountConfig acc = BuildImapAccountFromForm();
            if (string.IsNullOrWhiteSpace(acc.Email) || string.IsNullOrWhiteSpace(acc.IncomingHost))
            {
                ShowStatus("Enter Email and Incoming Host first.", false);
                return;
            }
            _storage.Data.Accounts.Add(acc);
            await _storage.SaveAccountsOnlyAsync();
            AccountOverlay.Visibility = Visibility.Collapsed;
            RebuildAccountFilters();
            RenderSettingsAccountsList();
            MainPivot.SelectedIndex = 1;
            Log("[AUTH] Added " + acc.Protocol + " account: " + acc.Email);
            await SyncAllAsync(true);
        }

        private AccountConfig FindAccount(string id)
        {
            return _storage.Data.Accounts.FirstOrDefault(a => a.Id == id);
        }

        private static string GetMonogram(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "?";
            string[] parts = name.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return (parts[0][0].ToString() + parts[parts.Length - 1][0].ToString()).ToUpperInvariant();
            return parts[0].Substring(0, Math.Min(2, parts[0].Length)).ToUpperInvariant();
        }

        private static string CleanSenderName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "(Unknown)";
            int lt = raw.IndexOf('<');
            if (lt > 1) return raw.Substring(0, lt).Trim(' ', '"');
            return raw.Trim();
        }

        private static string ExtractEmailAddress(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            int lt = raw.IndexOf('<');
            int gt = raw.IndexOf('>');
            if (lt >= 0 && gt > lt) return raw.Substring(lt + 1, gt - lt - 1).Trim();
            return raw.Trim();
        }

        private static void CopyToClipboard(string text)
        {
            try
            {
                DataPackage dp = new DataPackage();
                dp.SetText(text ?? string.Empty);
                Clipboard.SetContent(dp);
            }
            catch { }
        }

        private static void SelectComboByText(ComboBox cb, string value)
        {
            for (int i = 0; i < cb.Items.Count; i++)
            {
                ComboBoxItem item = cb.Items[i] as ComboBoxItem;
                if (item != null && string.Equals(item.Content.ToString(), value, StringComparison.OrdinalIgnoreCase))
                {
                    cb.SelectedIndex = i;
                    return;
                }
            }
            if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        }

        private static string GetComboText(ComboBox cb)
        {
            ComboBoxItem item = cb.SelectedItem as ComboBoxItem;
            return item != null ? item.Content.ToString() : string.Empty;
        }
    }
}
