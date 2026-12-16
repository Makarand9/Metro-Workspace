using System;
using System.Collections.Generic;

namespace MetroWorkspaceW10M.Models
{
    public class AccountConfig
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Email { get; set; }
        public string Provider { get; set; } // GoogleOAuth, MicrosoftGraph, GmailImap, YahooImap, ICloudImap, CustomImap, CustomPop3
        public string ColorHex { get; set; }
        public string Protocol { get; set; } // OAuth, IMAP4, POP3

        // IMAP / POP3 / SMTP settings
        public string IncomingHost { get; set; }
        public int IncomingPort { get; set; }
        public bool IncomingSsl { get; set; }
        public string OutgoingHost { get; set; }
        public int OutgoingPort { get; set; }
        public bool OutgoingSsl { get; set; }
        public bool OutgoingStartTls { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }

        // OAuth2 tokens (stored locally only)
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        public long TokenExpiryUtcTicks { get; set; }

        // Per-account sync & behavior settings
        public int SyncDays { get; set; }
        public int MaxMessages { get; set; }
        public bool SyncEmail { get; set; }
        public bool SyncContacts { get; set; }
        public bool SyncCalendar { get; set; }
        public bool SyncTasks { get; set; }
        public string Signature { get; set; }
        public bool Enabled { get; set; }

        public AccountConfig()
        {
            Id = Guid.NewGuid().ToString("N");
            DisplayName = string.Empty;
            Email = string.Empty;
            Provider = "CustomImap";
            ColorHex = "#0078D7";
            Protocol = "IMAP4";
            IncomingHost = string.Empty;
            IncomingPort = 993;
            IncomingSsl = true;
            OutgoingHost = string.Empty;
            OutgoingPort = 465;
            OutgoingSsl = true;
            OutgoingStartTls = false;
            Username = string.Empty;
            Password = string.Empty;
            AccessToken = string.Empty;
            RefreshToken = string.Empty;
            TokenExpiryUtcTicks = 0;
            SyncDays = 0;
            MaxMessages = 0;
            SyncEmail = true;
            SyncContacts = true;
            SyncCalendar = true;
            SyncTasks = true;
            Signature = "Sent from Metro Workspace on Windows 10 Mobile";
            Enabled = true;
        }
    }

    public class EmailAttachmentItem
    {
        public string AttachmentId { get; set; }
        public string FileName { get; set; }
        public string MimeType { get; set; }
        public long SizeBytes { get; set; }
        public string ContentId { get; set; }
        public bool IsInline { get; set; }
        public byte[] InlineData { get; set; }

        public EmailAttachmentItem()
        {
            AttachmentId = string.Empty;
            FileName = "attachment.bin";
            MimeType = "application/octet-stream";
            SizeBytes = 0;
            ContentId = string.Empty;
            IsInline = false;
            InlineData = null;
        }
    }

    public class MailMessageItem
    {
        public string Uid { get; set; }
        public string AccountId { get; set; }
        public string AccountEmail { get; set; }
        public string AccountColor { get; set; }
        public string Folder { get; set; }
        public string From { get; set; }
        public string To { get; set; }
        public string Cc { get; set; }
        public string Subject { get; set; }
        public string DateText { get; set; }
        public long DateUtcTicks { get; set; }
        public string Snippet { get; set; }
        public string BodyText { get; set; }
        public string BodyHtml { get; set; }
        public bool IsRead { get; set; }
        public bool IsStarred { get; set; }
        public bool HasAttachments { get; set; }
        public string ListUnsubscribe { get; set; }
        public List<EmailAttachmentItem> Attachments { get; set; }

        public MailMessageItem()
        {
            Uid = string.Empty;
            AccountId = string.Empty;
            AccountEmail = string.Empty;
            AccountColor = "#0078D7";
            Folder = "INBOX";
            From = string.Empty;
            To = string.Empty;
            Cc = string.Empty;
            Subject = "(No subject)";
            DateText = string.Empty;
            DateUtcTicks = 0;
            Snippet = string.Empty;
            BodyText = string.Empty;
            BodyHtml = string.Empty;
            IsRead = false;
            IsStarred = false;
            HasAttachments = false;
            ListUnsubscribe = string.Empty;
            Attachments = new List<EmailAttachmentItem>();
        }
    }

    public class ContactItem
    {
        public string Id { get; set; }
        public string AccountId { get; set; }
        public string DisplayName { get; set; }
        public string Email { get; set; }
        public string Phone { get; set; }
        public string Organization { get; set; }
        public string Source { get; set; }

        public ContactItem()
        {
            Id = string.Empty;
            AccountId = string.Empty;
            DisplayName = string.Empty;
            Email = string.Empty;
            Phone = string.Empty;
            Organization = string.Empty;
            Source = "Google";
        }
    }

    public class CalendarEventItem
    {
        public string Id { get; set; }
        public string AccountId { get; set; }
        public string Title { get; set; }
        public string StartText { get; set; }
        public string EndText { get; set; }
        public long StartUtcTicks { get; set; }
        public string Location { get; set; }
        public string Description { get; set; }
        public bool IsAllDay { get; set; }
        public string Source { get; set; }
        public string ColorHex { get; set; }

        public CalendarEventItem()
        {
            Id = string.Empty;
            AccountId = string.Empty;
            Title = "(Untitled Event)";
            StartText = string.Empty;
            EndText = string.Empty;
            StartUtcTicks = 0;
            Location = string.Empty;
            Description = string.Empty;
            IsAllDay = false;
            Source = "Google";
            ColorHex = "#0078D7";
        }
    }

    public class TaskItem
    {
        public string Id { get; set; }
        public string AccountId { get; set; }
        public string ListId { get; set; }
        public string Title { get; set; }
        public string Notes { get; set; }
        public string DueText { get; set; }
        public bool IsCompleted { get; set; }
        public string Source { get; set; }

        public TaskItem()
        {
            Id = string.Empty;
            AccountId = string.Empty;
            ListId = "@default";
            Title = string.Empty;
            Notes = string.Empty;
            DueText = string.Empty;
            IsCompleted = false;
            Source = "Google";
        }
    }

    public class OneDriveItem
    {
        public string Id { get; set; }
        public string AccountId { get; set; }
        public string Name { get; set; }
        public bool IsFolder { get; set; }
        public long SizeBytes { get; set; }
        public string SizeText { get; set; }
        public string ModifiedText { get; set; }
        public string ParentId { get; set; }
        public string WebUrl { get; set; }
        public string Provider { get; set; }
        public string MimeType { get; set; }

        public OneDriveItem()
        {
            Id = string.Empty;
            AccountId = string.Empty;
            Name = string.Empty;
            IsFolder = false;
            SizeBytes = 0;
            SizeText = string.Empty;
            ModifiedText = string.Empty;
            ParentId = string.Empty;
            WebUrl = string.Empty;
            Provider = "MicrosoftGraph";
            MimeType = string.Empty;
        }
    }

    public class NoteItem
    {
        public string Id { get; set; }
        public string AccountId { get; set; }
        public string Title { get; set; }
        public string SectionName { get; set; }
        public string ModifiedText { get; set; }
        public string ContentText { get; set; }
        public string Source { get; set; }

        public NoteItem()
        {
            Id = string.Empty;
            AccountId = string.Empty;
            Title = "(Untitled Note)";
            SectionName = "Quick Notes";
            ModifiedText = string.Empty;
            ContentText = string.Empty;
            Source = "OneNote";
        }
    }

    public class WorkspaceSettings
    {
        public string Theme { get; set; }
        public string AccentHex { get; set; }
        public string GoogleClientId { get; set; }
        public string GoogleClientSecret { get; set; }
        public string MicrosoftClientId { get; set; }
        public int DefaultSyncDays { get; set; }
        public int DefaultMaxMessages { get; set; }
        public int AutoRefreshMinutes { get; set; }
        public bool AutoLoadRemoteImages { get; set; }
        public bool ShowSnippets { get; set; }
        public bool CompactList { get; set; }
        public bool MarkReadOnOpen { get; set; }
        public bool ConfirmBeforeDelete { get; set; }
        public bool EnableLiveTiles { get; set; }
        public bool EnableToastNotifications { get; set; }
        public string FontSize { get; set; } // Small, Normal, Large
        public string DefaultSignature { get; set; }

        public WorkspaceSettings()
        {
            Theme = "AMOLED Black";
            AccentHex = "#00ABA9";
            GoogleClientId = string.Empty;
            GoogleClientSecret = string.Empty;
            MicrosoftClientId = string.Empty;
            DefaultSyncDays = 90;
            DefaultMaxMessages = 50;
            AutoRefreshMinutes = 15;
            AutoLoadRemoteImages = true;
            ShowSnippets = true;
            CompactList = false;
            MarkReadOnOpen = true;
            ConfirmBeforeDelete = true;
            EnableLiveTiles = true;
            EnableToastNotifications = true;
            FontSize = "Normal";
            DefaultSignature = "Sent from Metro Workspace on Windows 10 Mobile";
        }
    }

    public class WorkspaceStoreData
    {
        public WorkspaceSettings Settings { get; set; }
        public List<AccountConfig> Accounts { get; set; }
        public List<MailMessageItem> Messages { get; set; }
        public List<ContactItem> Contacts { get; set; }
        public List<CalendarEventItem> Events { get; set; }
        public List<TaskItem> Tasks { get; set; }
        public List<OneDriveItem> DriveItems { get; set; }
        public List<NoteItem> Notes { get; set; }

        public WorkspaceStoreData()
        {
            Settings = new WorkspaceSettings();
            Accounts = new List<AccountConfig>();
            Messages = new List<MailMessageItem>();
            Contacts = new List<ContactItem>();
            Events = new List<CalendarEventItem>();
            Tasks = new List<TaskItem>();
            DriveItems = new List<OneDriveItem>();
            Notes = new List<NoteItem>();
        }
    }
}
