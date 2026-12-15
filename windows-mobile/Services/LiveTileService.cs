using System;
using System.Collections.Generic;
using System.Text;
using MetroWorkspaceW10M.Models;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace MetroWorkspaceW10M.Services
{
    public static class LiveTileService
    {
        public static void UpdateTileAndBadge(WorkspaceStoreData data)
        {
            if (data == null || data.Settings == null) return;

            if (!data.Settings.EnableLiveTiles)
            {
                ClearTileAndBadge();
                return;
            }

            try
            {
                List<MailMessageItem> unreadMails = new List<MailMessageItem>();
                for (int i = 0; i < data.Messages.Count; i++)
                {
                    if (!data.Messages[i].IsRead) unreadMails.Add(data.Messages[i]);
                }

                int unreadCount = unreadMails.Count;
                int openTasks = 0;
                for (int i = 0; i < data.Tasks.Count; i++)
                {
                    if (!data.Tasks[i].IsCompleted) openTasks++;
                }

                long nowTicks = DateTime.UtcNow.Ticks;
                CalendarEventItem nextEvent = null;
                int upcomingEvents = 0;
                for (int i = 0; i < data.Events.Count; i++)
                {
                    if (data.Events[i].StartUtcTicks >= nowTicks - TimeSpan.FromHours(1).Ticks)
                    {
                        upcomingEvents++;
                        if (nextEvent == null) nextEvent = data.Events[i];
                    }
                }

                // 1. Update Start Tile Badge + Lock Screen Quick Status Count
                UpdateBadge(unreadCount);

                // 2. Update Start Screen Live Tile Queue + Lock Screen Detailed Status
                TileUpdater updater = TileUpdateManager.CreateTileUpdaterForApplication();
                updater.EnableNotificationQueue(true);
                updater.Clear();

                List<string> tileXmlCards = new List<string>();

                // Card A: Workspace Overview (Medium, Wide, Large)
                string overviewLine1 = unreadCount + (unreadCount == 1 ? " unread email" : " unread emails");
                string overviewLine2 = upcomingEvents + (upcomingEvents == 1 ? " upcoming event" : " upcoming events")
                    + "  |  " + openTasks + (openTasks == 1 ? " open task" : " open tasks");
                string overviewLine3 = data.DriveItems.Count + " files  |  " + data.Notes.Count + " notes";
                tileXmlCards.Add(BuildAdaptiveTileXml("METRO WORKSPACE", overviewLine1, overviewLine2, overviewLine3));

                // Card B: Next Upcoming Calendar Event (if any)
                if (nextEvent != null)
                {
                    string evTitle = Truncate(nextEvent.Title, 60);
                    string evWhen = string.IsNullOrWhiteSpace(nextEvent.StartText) ? "Upcoming" : nextEvent.StartText;
                    string evLoc = string.IsNullOrWhiteSpace(nextEvent.Location) ? nextEvent.Source : nextEvent.Location;
                    tileXmlCards.Add(BuildAdaptiveTileXml("NEXT EVENT", evTitle, evWhen, evLoc));
                }

                // Cards C..E: Up to 3 Latest Unread Emails (pushed last so newest unread email sits on top for Lock Screen Detailed Status)
                int maxMailCards = Math.Min(3, unreadMails.Count);
                for (int i = maxMailCards - 1; i >= 0; i--)
                {
                    MailMessageItem m = unreadMails[i];
                    string sender = ExtractSenderName(m.From);
                    string subj = Truncate(string.IsNullOrWhiteSpace(m.Subject) ? "(No subject)" : m.Subject, 64);
                    string snip = Truncate(string.IsNullOrWhiteSpace(m.Snippet) ? m.DateText : m.Snippet, 90);
                    tileXmlCards.Add(BuildAdaptiveTileXml(sender, subj, snip, m.DateText));
                }

                for (int i = 0; i < tileXmlCards.Count; i++)
                {
                    XmlDocument doc = new XmlDocument();
                    doc.LoadXml(tileXmlCards[i]);
                    TileNotification notif = new TileNotification(doc);
                    notif.Tag = "mw" + i;
                    updater.Update(notif);
                }
            }
            catch
            {
                // Ignore OS-level tile/notification restrictions
            }
        }

        public static void ClearTileAndBadge()
        {
            try
            {
                TileUpdateManager.CreateTileUpdaterForApplication().Clear();
            }
            catch { }
            try
            {
                BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear();
            }
            catch { }
        }

        public static void ShowNewMailToast(List<MailMessageItem> newUnreadMails, bool enabled)
        {
            if (!enabled || newUnreadMails == null || newUnreadMails.Count == 0) return;
            try
            {
                string title;
                string line1;
                string line2;

                if (newUnreadMails.Count == 1)
                {
                    MailMessageItem m = newUnreadMails[0];
                    title = ExtractSenderName(m.From);
                    line1 = Truncate(string.IsNullOrWhiteSpace(m.Subject) ? "(No subject)" : m.Subject, 70);
                    line2 = Truncate(m.Snippet ?? string.Empty, 100);
                }
                else
                {
                    MailMessageItem latest = newUnreadMails[0];
                    title = newUnreadMails.Count + " new emails in Metro Workspace";
                    line1 = ExtractSenderName(latest.From) + ": " + Truncate(latest.Subject ?? "(No subject)", 55);
                    line2 = "and " + (newUnreadMails.Count - 1) + " more unread";
                }

                StringBuilder sb = new StringBuilder();
                sb.Append("<toast>");
                sb.Append("<visual>");
                sb.Append("<binding template=\"ToastGeneric\">");
                sb.Append("<text>").Append(EscapeXml(title)).Append("</text>");
                sb.Append("<text>").Append(EscapeXml(line1)).Append("</text>");
                if (!string.IsNullOrWhiteSpace(line2))
                {
                    sb.Append("<text>").Append(EscapeXml(line2)).Append("</text>");
                }
                sb.Append("</binding>");
                sb.Append("</visual>");
                sb.Append("</toast>");

                XmlDocument toastXml = new XmlDocument();
                toastXml.LoadXml(sb.ToString());
                ToastNotification toast = new ToastNotification(toastXml);
                toast.Tag = "mw_newmail";
                toast.Group = "metro_workspace";
                ToastNotificationManager.CreateToastNotifier().Show(toast);
            }
            catch
            {
                // Ignore if user disabled notifications in Windows Settings
            }
        }

        private static void UpdateBadge(int count)
        {
            try
            {
                BadgeUpdater badgeUpdater = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
                if (count <= 0)
                {
                    badgeUpdater.Clear();
                    return;
                }
                int capped = Math.Min(99, count);
                XmlDocument badgeXml = new XmlDocument();
                badgeXml.LoadXml("<badge value=\"" + capped + "\"/>");
                badgeUpdater.Update(new BadgeNotification(badgeXml));
            }
            catch { }
        }

        private static string BuildAdaptiveTileXml(string heading, string line1, string line2, string line3)
        {
            string h = EscapeXml(Truncate(heading, 36));
            string l1 = EscapeXml(Truncate(line1, 70));
            string l2 = EscapeXml(Truncate(line2, 90));
            string l3 = EscapeXml(Truncate(line3, 70));

            StringBuilder sb = new StringBuilder();
            sb.Append("<tile><visual branding=\"nameAndLogo\">");

            // Medium (150x150)
            sb.Append("<binding template=\"TileMedium\" branding=\"name\">");
            sb.Append("<text hint-style=\"caption\" hint-wrap=\"true\" hint-maxLines=\"1\">").Append(h).Append("</text>");
            sb.Append("<text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"2\">").Append(l1).Append("</text>");
            if (!string.IsNullOrWhiteSpace(l2))
            {
                sb.Append("<text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"1\">").Append(l2).Append("</text>");
            }
            sb.Append("</binding>");

            // Wide (310x150) - Also drives Windows 10 Mobile Lock Screen Detailed Status
            sb.Append("<binding template=\"TileWide\" branding=\"nameAndLogo\">");
            sb.Append("<text hint-style=\"body\" hint-wrap=\"true\" hint-maxLines=\"1\">").Append(h).Append("</text>");
            sb.Append("<text hint-style=\"caption\" hint-wrap=\"true\" hint-maxLines=\"2\">").Append(l1).Append("</text>");
            if (!string.IsNullOrWhiteSpace(l2))
            {
                sb.Append("<text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"2\">").Append(l2).Append("</text>");
            }
            sb.Append("</binding>");

            // Large (310x310)
            sb.Append("<binding template=\"TileLarge\" branding=\"nameAndLogo\">");
            sb.Append("<text hint-style=\"subtitle\" hint-wrap=\"true\" hint-maxLines=\"1\">").Append(h).Append("</text>");
            sb.Append("<text hint-style=\"body\" hint-wrap=\"true\" hint-maxLines=\"2\">").Append(l1).Append("</text>");
            if (!string.IsNullOrWhiteSpace(l2))
            {
                sb.Append("<text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"3\">").Append(l2).Append("</text>");
            }
            if (!string.IsNullOrWhiteSpace(l3))
            {
                sb.Append("<text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"2\">").Append(l3).Append("</text>");
            }
            sb.Append("</binding>");

            sb.Append("</visual></tile>");
            return sb.ToString();
        }

        private static string ExtractSenderName(string from)
        {
            if (string.IsNullOrWhiteSpace(from)) return "New Mail";
            string s = from.Trim();
            int lt = s.IndexOf('<');
            if (lt > 0)
            {
                s = s.Substring(0, lt).Trim().Trim('"');
            }
            return string.IsNullOrWhiteSpace(s) ? "New Mail" : s;
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string clean = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return clean.Length > maxLen ? clean.Substring(0, maxLen - 1) + "..." : clean;
        }

        private static string EscapeXml(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            StringBuilder sb = new StringBuilder(s.Length + 16);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '&') sb.Append("&amp;");
                else if (ch == '<') sb.Append("&lt;");
                else if (ch == '>') sb.Append("&gt;");
                else if (ch == '"') sb.Append("&quot;");
                else if (ch == '\'') sb.Append("&apos;");
                else if (ch >= 0x20 || ch == '\t' || ch == '\n' || ch == '\r') sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
