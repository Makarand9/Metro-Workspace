using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MetroWorkspaceW10M.Models;
using Windows.Networking;
using Windows.Networking.Sockets;

namespace MetroWorkspaceW10M.Services
{
    public class ImapPopSmtpService
    {
        public static void ApplyPreset(AccountConfig acc, string provider)
        {
            acc.Provider = provider;
            if (provider == "GmailImap")
            {
                acc.Protocol = "IMAP4";
                acc.IncomingHost = "imap.gmail.com";
                acc.IncomingPort = 993;
                acc.IncomingSsl = true;
                acc.OutgoingHost = "smtp.gmail.com";
                acc.OutgoingPort = 465;
                acc.OutgoingSsl = true;
                acc.OutgoingStartTls = false;
                acc.ColorHex = "#EA4335";
            }
            else if (provider == "YahooImap")
            {
                acc.Protocol = "IMAP4";
                acc.IncomingHost = "imap.mail.yahoo.com";
                acc.IncomingPort = 993;
                acc.IncomingSsl = true;
                acc.OutgoingHost = "smtp.mail.yahoo.com";
                acc.OutgoingPort = 465;
                acc.OutgoingSsl = true;
                acc.OutgoingStartTls = false;
                acc.ColorHex = "#720E9E";
            }
            else if (provider == "ICloudImap")
            {
                acc.Protocol = "IMAP4";
                acc.IncomingHost = "imap.mail.me.com";
                acc.IncomingPort = 993;
                acc.IncomingSsl = true;
                acc.OutgoingHost = "smtp.mail.me.com";
                acc.OutgoingPort = 587;
                acc.OutgoingSsl = false;
                acc.OutgoingStartTls = true;
                acc.ColorHex = "#0078D7";
            }
            else if (provider == "CustomPop3")
            {
                acc.Protocol = "POP3";
                if (acc.IncomingPort == 0 || acc.IncomingPort == 993) acc.IncomingPort = 995;
                acc.IncomingSsl = true;
                if (acc.OutgoingPort == 0) acc.OutgoingPort = 465;
                acc.OutgoingSsl = true;
                acc.OutgoingStartTls = false;
            }
            else
            {
                acc.Protocol = "IMAP4";
                if (acc.IncomingPort == 0) acc.IncomingPort = 993;
                acc.IncomingSsl = true;
                if (acc.OutgoingPort == 0) acc.OutgoingPort = 465;
                acc.OutgoingSsl = true;
            }
        }

        public async Task<string> TestConnectionAsync(AccountConfig acc)
        {
            try
            {
                if (string.Equals(acc.Protocol, "POP3", StringComparison.OrdinalIgnoreCase))
                {
                    using (StreamSocket sock = new StreamSocket())
                    {
                        await ConnectSocketAsync(sock, acc.IncomingHost, acc.IncomingPort, acc.IncomingSsl);
                        using (StreamReader reader = new StreamReader(sock.InputStream.AsStreamForRead(), Encoding.UTF8))
                        using (StreamWriter writer = new StreamWriter(sock.OutputStream.AsStreamForWrite(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true })
                        {
                            string greet = await reader.ReadLineAsync();
                            if (greet == null || !greet.StartsWith("+OK")) return "POP3 greeting failed: " + greet;
                            string user = string.IsNullOrWhiteSpace(acc.Username) ? acc.Email : acc.Username;
                            await writer.WriteLineAsync("USER " + user);
                            string r1 = await reader.ReadLineAsync();
                            if (r1 == null || !r1.StartsWith("+OK")) return "POP3 USER failed: " + r1;
                            await writer.WriteLineAsync("PASS " + acc.Password);
                            string r2 = await reader.ReadLineAsync();
                            if (r2 == null || !r2.StartsWith("+OK")) return "POP3 login rejected. Check App Password.";
                            await writer.WriteLineAsync("QUIT");
                            return string.Empty;
                        }
                    }
                }
                else
                {
                    using (StreamSocket sock = new StreamSocket())
                    {
                        await ConnectSocketAsync(sock, acc.IncomingHost, acc.IncomingPort, acc.IncomingSsl);
                        using (StreamReader reader = new StreamReader(sock.InputStream.AsStreamForRead(), Encoding.UTF8))
                        using (StreamWriter writer = new StreamWriter(sock.OutputStream.AsStreamForWrite(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true })
                        {
                            await reader.ReadLineAsync();
                            string user = string.IsNullOrWhiteSpace(acc.Username) ? acc.Email : acc.Username;
                            await writer.WriteLineAsync("A01 LOGIN \"" + EscapeImap(user) + "\" \"" + EscapeImap(acc.Password) + "\"");
                            string loginResp = await ReadUntilTagAsync(reader, "A01");
                            if (loginResp.IndexOf("A01 OK", StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                return "IMAP login rejected. Verify App Password & IMAP enabled.";
                            }
                            await writer.WriteLineAsync("A02 LOGOUT");
                            return string.Empty;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                return "Connection failed: " + ex.Message;
            }
        }

        public async Task<List<MailMessageItem>> FetchMessagesAsync(AccountConfig acc, string folder, int maxMessages)
        {
            if (string.Equals(acc.Protocol, "POP3", StringComparison.OrdinalIgnoreCase))
            {
                return await FetchPop3Async(acc, maxMessages);
            }
            return await FetchImapAsync(acc, folder, maxMessages);
        }

        private async Task<List<MailMessageItem>> FetchImapAsync(AccountConfig acc, string folder, int maxMessages)
        {
            List<MailMessageItem> results = new List<MailMessageItem>();
            int cap = maxMessages <= 0 ? int.MaxValue : Math.Max(5, maxMessages);

            using (StreamSocket sock = new StreamSocket())
            {
                await ConnectSocketAsync(sock, acc.IncomingHost, acc.IncomingPort, acc.IncomingSsl);
                using (StreamReader reader = new StreamReader(sock.InputStream.AsStreamForRead(), Encoding.UTF8))
                using (StreamWriter writer = new StreamWriter(sock.OutputStream.AsStreamForWrite(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true })
                {
                    await reader.ReadLineAsync(); // greeting
                    string user = string.IsNullOrWhiteSpace(acc.Username) ? acc.Email : acc.Username;
                    await writer.WriteLineAsync("A01 LOGIN \"" + EscapeImap(user) + "\" \"" + EscapeImap(acc.Password) + "\"");
                    string loginResp = await ReadUntilTagAsync(reader, "A01");
                    if (loginResp.IndexOf("A01 OK", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        throw new Exception("IMAP login failed for " + acc.Email);
                    }

                    string imapBox = MapImapFolder(acc, folder);
                    await writer.WriteLineAsync("A02 SELECT \"" + EscapeImap(imapBox) + "\"");
                    string selResp = await ReadUntilTagAsync(reader, "A02");
                    if (selResp.IndexOf("A02 OK", StringComparison.OrdinalIgnoreCase) < 0 && imapBox != "INBOX")
                    {
                        imapBox = "INBOX";
                        await writer.WriteLineAsync("A02 SELECT \"INBOX\"");
                        selResp = await ReadUntilTagAsync(reader, "A02");
                    }

                    int exists = ParseImapExists(selResp);
                    if (exists <= 0)
                    {
                        await writer.WriteLineAsync("A99 LOGOUT");
                        return results;
                    }

                    int startSeq = (cap == int.MaxValue || exists <= cap) ? 1 : (exists - cap + 1);
                    int tagNum = 10;
                    for (int seq = exists; seq >= startSeq; seq--)
                    {
                        string tag = "A" + tagNum.ToString("D3");
                        tagNum++;
                        await writer.WriteLineAsync(tag + " FETCH " + seq + " (UID FLAGS BODY.PEEK[HEADER.FIELDS (FROM TO CC SUBJECT DATE)] BODY.PEEK[TEXT]<0.14000>)");
                        string raw = await ReadUntilTagAsync(reader, tag);
                        MailMessageItem item = ParseImapFetchBlock(raw, acc, folder, seq);
                        if (item != null) results.Add(item);
                    }

                    await writer.WriteLineAsync("A99 LOGOUT");
                }
            }
            return results;
        }

        private async Task<List<MailMessageItem>> FetchPop3Async(AccountConfig acc, int maxMessages)
        {
            List<MailMessageItem> results = new List<MailMessageItem>();
            int cap = maxMessages <= 0 ? int.MaxValue : Math.Max(5, maxMessages);

            using (StreamSocket sock = new StreamSocket())
            {
                await ConnectSocketAsync(sock, acc.IncomingHost, acc.IncomingPort, acc.IncomingSsl);
                using (StreamReader reader = new StreamReader(sock.InputStream.AsStreamForRead(), Encoding.UTF8))
                using (StreamWriter writer = new StreamWriter(sock.OutputStream.AsStreamForWrite(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true })
                {
                    await reader.ReadLineAsync();
                    string user = string.IsNullOrWhiteSpace(acc.Username) ? acc.Email : acc.Username;
                    await writer.WriteLineAsync("USER " + user);
                    await reader.ReadLineAsync();
                    await writer.WriteLineAsync("PASS " + acc.Password);
                    string passResp = await reader.ReadLineAsync();
                    if (passResp == null || !passResp.StartsWith("+OK"))
                    {
                        throw new Exception("POP3 login failed for " + acc.Email);
                    }

                    await writer.WriteLineAsync("STAT");
                    string stat = await reader.ReadLineAsync();
                    int total = 0;
                    if (!string.IsNullOrEmpty(stat) && stat.StartsWith("+OK"))
                    {
                        string[] parts = stat.Split(' ');
                        if (parts.Length >= 2) int.TryParse(parts[1], out total);
                    }

                    int start = (cap == int.MaxValue || total <= cap) ? 1 : (total - cap + 1);
                    for (int i = total; i >= start; i--)
                    {
                        await writer.WriteLineAsync("TOP " + i + " 120");
                        string status = await reader.ReadLineAsync();
                        if (status == null || !status.StartsWith("+OK")) continue;

                        StringBuilder sb = new StringBuilder();
                        while (true)
                        {
                            string line = await reader.ReadLineAsync();
                            if (line == null || line == ".") break;
                            sb.AppendLine(line);
                        }
                        MailMessageItem item = ParseRawRfc822(sb.ToString(), acc, "INBOX", "pop-" + i);
                        if (item != null) results.Add(item);
                    }

                    await writer.WriteLineAsync("QUIT");
                }
            }
            return results;
        }

        public async Task<string> SendSmtpAsync(AccountConfig acc, string to, string cc, string bcc, string subject, string body, List<EmailAttachmentItem> attachments)
        {
            if (string.IsNullOrWhiteSpace(acc.OutgoingHost)) return "Outgoing SMTP server is not configured.";
            try
            {
                using (StreamSocket sock = new StreamSocket())
                {
                    bool directTls = acc.OutgoingSsl && !acc.OutgoingStartTls;
                    await ConnectSocketAsync(sock, acc.OutgoingHost, acc.OutgoingPort, directTls);

                    StreamReader reader = new StreamReader(sock.InputStream.AsStreamForRead(), Encoding.UTF8);
                    StreamWriter writer = new StreamWriter(sock.OutputStream.AsStreamForWrite(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };

                    await ReadSmtpResponseAsync(reader);
                    await writer.WriteLineAsync("EHLO metroworkspace.local");
                    await ReadSmtpResponseAsync(reader);

                    if (acc.OutgoingStartTls)
                    {
                        await writer.WriteLineAsync("STARTTLS");
                        string tlsResp = await ReadSmtpResponseAsync(reader);
                        if (!tlsResp.StartsWith("220")) return "SMTP STARTTLS rejected: " + tlsResp;
                        await sock.UpgradeToSslAsync(SocketProtectionLevel.Tls12, new HostName(acc.OutgoingHost));
                        reader = new StreamReader(sock.InputStream.AsStreamForRead(), Encoding.UTF8);
                        writer = new StreamWriter(sock.OutputStream.AsStreamForWrite(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                        await writer.WriteLineAsync("EHLO metroworkspace.local");
                        await ReadSmtpResponseAsync(reader);
                    }

                    string user = string.IsNullOrWhiteSpace(acc.Username) ? acc.Email : acc.Username;
                    await writer.WriteLineAsync("AUTH LOGIN");
                    await ReadSmtpResponseAsync(reader);
                    await writer.WriteLineAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(user)));
                    await ReadSmtpResponseAsync(reader);
                    await writer.WriteLineAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(acc.Password ?? string.Empty)));
                    string authResp = await ReadSmtpResponseAsync(reader);
                    if (!authResp.StartsWith("235")) return "SMTP auth rejected: " + authResp;

                    await writer.WriteLineAsync("MAIL FROM:<" + acc.Email + ">");
                    await ReadSmtpResponseAsync(reader);

                    List<string> allRcpts = new List<string>();
                    AddAddresses(allRcpts, to);
                    AddAddresses(allRcpts, cc);
                    AddAddresses(allRcpts, bcc);
                    for (int i = 0; i < allRcpts.Count; i++)
                    {
                        await writer.WriteLineAsync("RCPT TO:<" + allRcpts[i] + ">");
                        await ReadSmtpResponseAsync(reader);
                    }

                    await writer.WriteLineAsync("DATA");
                    string dataResp = await ReadSmtpResponseAsync(reader);
                    if (!dataResp.StartsWith("354")) return "SMTP DATA rejected: " + dataResp;

                    StringBuilder msg = new StringBuilder();
                    msg.Append("From: ").Append(acc.Email).Append("\r\n");
                    msg.Append("To: ").Append(to).Append("\r\n");
                    if (!string.IsNullOrWhiteSpace(cc)) msg.Append("Cc: ").Append(cc).Append("\r\n");
                    msg.Append("Subject: ").Append(subject).Append("\r\n");
                    msg.Append("Date: ").Append(DateTimeOffset.Now.ToString("r")).Append("\r\n");
                    msg.Append("MIME-Version: 1.0\r\n");
                    if (attachments == null || attachments.Count == 0)
                    {
                        msg.Append("Content-Type: text/plain; charset=UTF-8\r\n");
                        msg.Append("\r\n");
                        msg.Append((body ?? string.Empty).Replace("\r\n.", "\r\n.."));
                    }
                    else
                    {
                        string boundary = "mw_smtp_" + Guid.NewGuid().ToString("N");
                        msg.Append("Content-Type: multipart/mixed; boundary=\"").Append(boundary).Append("\"\r\n");
                        msg.Append("\r\n");
                        msg.Append("--").Append(boundary).Append("\r\n");
                        msg.Append("Content-Type: text/plain; charset=UTF-8\r\n\r\n");
                        msg.Append((body ?? string.Empty).Replace("\r\n.", "\r\n..")).Append("\r\n");
                        for (int ai = 0; ai < attachments.Count; ai++)
                        {
                            EmailAttachmentItem att = attachments[ai];
                            if (att == null || att.InlineData == null || att.InlineData.Length == 0) continue;
                            string safeFile = (att.FileName ?? "attachment.bin").Replace("\"", string.Empty);
                            string ct = string.IsNullOrWhiteSpace(att.MimeType) ? "application/octet-stream" : att.MimeType;
                            msg.Append("--").Append(boundary).Append("\r\n");
                            msg.Append("Content-Type: ").Append(ct).Append("; name=\"").Append(safeFile).Append("\"\r\n");
                            msg.Append("Content-Disposition: attachment; filename=\"").Append(safeFile).Append("\"\r\n");
                            msg.Append("Content-Transfer-Encoding: base64\r\n\r\n");
                            string b64 = Convert.ToBase64String(att.InlineData);
                            for (int pos = 0; pos < b64.Length; pos += 76)
                            {
                                int len = Math.Min(76, b64.Length - pos);
                                msg.Append(b64.Substring(pos, len)).Append("\r\n");
                            }
                        }
                        msg.Append("--").Append(boundary).Append("--");
                    }
                    msg.Append("\r\n.");

                    await writer.WriteLineAsync(msg.ToString());
                    string endResp = await ReadSmtpResponseAsync(reader);
                    await writer.WriteLineAsync("QUIT");

                    if (!endResp.StartsWith("250")) return "SMTP send failed: " + endResp;
                    return string.Empty;
                }
            }
            catch (Exception ex)
            {
                return "SMTP error: " + ex.Message;
            }
        }

        private static async Task ConnectSocketAsync(StreamSocket sock, string host, int port, bool useTls)
        {
            HostName hn = new HostName(host.Trim());
            if (useTls)
            {
                await sock.ConnectAsync(hn, port.ToString(), SocketProtectionLevel.Tls12);
            }
            else
            {
                await sock.ConnectAsync(hn, port.ToString(), SocketProtectionLevel.PlainSocket);
            }
        }

        private static async Task<string> ReadUntilTagAsync(StreamReader reader, string tag)
        {
            StringBuilder sb = new StringBuilder();
            int guard = 0;
            while (guard < 4000)
            {
                guard++;
                string line = await reader.ReadLineAsync();
                if (line == null) break;
                sb.AppendLine(line);
                if (line.StartsWith(tag + " ", StringComparison.OrdinalIgnoreCase)) break;
            }
            return sb.ToString();
        }

        private static async Task<string> ReadSmtpResponseAsync(StreamReader reader)
        {
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                string line = await reader.ReadLineAsync();
                if (line == null) break;
                sb.AppendLine(line);
                if (line.Length >= 4 && line[3] == ' ') break;
                if (line.Length < 4) break;
            }
            return sb.ToString().Trim();
        }

        private static int ParseImapExists(string resp)
        {
            Match m = Regex.Match(resp, "\\*\\s+(\\d+)\\s+EXISTS", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                int n;
                if (int.TryParse(m.Groups[1].Value, out n)) return n;
            }
            return 0;
        }

        private static MailMessageItem ParseImapFetchBlock(string raw, AccountConfig acc, string folder, int seq)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string uid = "seq-" + seq;
            Match um = Regex.Match(raw, "UID\\s+(\\d+)", RegexOptions.IgnoreCase);
            if (um.Success) uid = um.Groups[1].Value;

            bool isRead = raw.IndexOf("\\Seen", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isStarred = raw.IndexOf("\\Flagged", StringComparison.OrdinalIgnoreCase) >= 0;

            MailMessageItem item = ParseRawRfc822(raw, acc, folder, uid);
            item.IsRead = isRead;
            item.IsStarred = isStarred;
            return item;
        }

        private static MailMessageItem ParseRawRfc822(string raw, AccountConfig acc, string folder, string uid)
        {
            MailMessageItem item = new MailMessageItem
            {
                Uid = uid,
                AccountId = acc.Id,
                AccountEmail = acc.Email,
                AccountColor = acc.ColorHex,
                Folder = string.IsNullOrEmpty(folder) ? "INBOX" : folder,
                From = ExtractHeader(raw, "From"),
                To = ExtractHeader(raw, "To"),
                Cc = ExtractHeader(raw, "Cc"),
                Subject = DecodeMimeWord(ExtractHeader(raw, "Subject")),
                DateUtcTicks = DateTime.UtcNow.Ticks
            };
            if (string.IsNullOrWhiteSpace(item.Subject)) item.Subject = "(No subject)";
            item.From = DecodeMimeWord(item.From);

            string dateHdr = ExtractHeader(raw, "Date");
            DateTimeOffset dto;
            if (!string.IsNullOrEmpty(dateHdr) && DateTimeOffset.TryParse(dateHdr, out dto))
            {
                item.DateUtcTicks = dto.UtcTicks;
                DateTimeOffset loc = dto.ToLocalTime();
                item.DateText = (loc.Date == DateTime.Now.Date) ? loc.ToString("h:mm tt") : loc.ToString("MMM d");
            }
            else
            {
                item.DateText = DateTime.Now.ToString("MMM d");
            }

            // Extract body portion after BODY[TEXT] or blank line
            string body = raw;
            int textIdx = raw.IndexOf("BODY[TEXT]", StringComparison.OrdinalIgnoreCase);
            if (textIdx >= 0)
            {
                int nl = raw.IndexOf('\n', textIdx);
                if (nl >= 0) body = raw.Substring(nl + 1);
            }
            else
            {
                int sep = raw.IndexOf("\r\n\r\n");
                if (sep >= 0) body = raw.Substring(sep + 4);
            }

            // Clean trailing IMAP tag
            int endTag = body.LastIndexOf("\nA");
            if (endTag > 0) body = body.Substring(0, endTag);
            body = body.TrimEnd(')', ' ', '\r', '\n');

            item.ListUnsubscribe = ExtractHeader(raw, "List-Unsubscribe");
            string rootContentType = ExtractHeader(raw, "Content-Type");
            string rootEncoding = ExtractHeader(raw, "Content-Transfer-Encoding");
            string parsedPlain = string.Empty;
            string parsedHtml = string.Empty;
            List<EmailAttachmentItem> parsedAtts = new List<EmailAttachmentItem>();

            ParseMimeEntity(rootContentType, rootEncoding, string.Empty, string.Empty, body, ref parsedPlain, ref parsedHtml, parsedAtts, 0);

            if (!string.IsNullOrEmpty(parsedHtml))
            {
                item.BodyHtml = parsedHtml;
                item.BodyText = !string.IsNullOrEmpty(parsedPlain) ? parsedPlain : StripHtml(parsedHtml);
            }
            else if (!string.IsNullOrEmpty(parsedPlain))
            {
                item.BodyText = parsedPlain;
            }
            else if (body.IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0 || body.IndexOf("<div", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                item.BodyHtml = DecodeQuotedPrintable(body);
                item.BodyText = StripHtml(item.BodyHtml);
            }
            else
            {
                item.BodyText = DecodeQuotedPrintable(body);
            }

            if (parsedAtts.Count > 0)
            {
                item.Attachments = parsedAtts;
                bool hasNonInline = false;
                for (int k = 0; k < parsedAtts.Count; k++) { if (!parsedAtts[k].IsInline) { hasNonInline = true; break; } }
                item.HasAttachments = hasNonInline;
            }

            string snip = Regex.Replace(item.BodyText ?? string.Empty, "\\s+", " ").Trim();
            item.Snippet = snip.Length > 140 ? snip.Substring(0, 140) + "..." : snip;
            return item;
        }

        private static void ParseMimeEntity(string contentType, string transferEnc, string contentId, string contentDisp, string body, ref string plain, ref string html, List<EmailAttachmentItem> attachments, int depth)
        {
            if (depth > 6 || string.IsNullOrEmpty(body)) return;
            string ct = contentType ?? string.Empty;
            string enc = (transferEnc ?? string.Empty).Trim().ToLowerInvariant();
            string cid = (contentId ?? string.Empty).Trim().Trim('<', '>').Trim();
            string disp = contentDisp ?? string.Empty;

            Match bm = Regex.Match(ct, "boundary\\s*=\\s*\"?([^\"\\s;]+)\"?", RegexOptions.IgnoreCase);
            if (ct.IndexOf("multipart/", StringComparison.OrdinalIgnoreCase) >= 0 && bm.Success)
            {
                string boundary = "--" + bm.Groups[1].Value;
                string[] parts = body.Split(new[] { boundary }, StringSplitOptions.None);
                for (int i = 1; i < parts.Length; i++)
                {
                    string part = parts[i];
                    if (part.StartsWith("--")) break;
                    part = part.TrimStart('\r', '\n');
                    int sep = part.IndexOf("\r\n\r\n");
                    int sepLen = 4;
                    if (sep < 0)
                    {
                        sep = part.IndexOf("\n\n");
                        sepLen = 2;
                    }
                    if (sep < 0) continue;
                    string hdrBlock = part.Substring(0, sep);
                    string partBody = part.Substring(sep + sepLen).TrimEnd('\r', '\n');

                    string pCt = ExtractHeader(hdrBlock, "Content-Type");
                    string pEnc = ExtractHeader(hdrBlock, "Content-Transfer-Encoding");
                    string pCid = ExtractHeader(hdrBlock, "Content-ID");
                    string pDisp = ExtractHeader(hdrBlock, "Content-Disposition");
                    ParseMimeEntity(pCt, pEnc, pCid, pDisp, partBody, ref plain, ref html, attachments, depth + 1);
                }
                return;
            }

            string mimeOnly = ct.Split(';')[0].Trim().ToLowerInvariant();
            bool isAtt = disp.IndexOf("attachment", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isInline = disp.IndexOf("inline", StringComparison.OrdinalIgnoreCase) >= 0 || !string.IsNullOrEmpty(cid);

            if ((mimeOnly == "text/html" || (string.IsNullOrEmpty(mimeOnly) && body.IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0)) && !isAtt)
            {
                string decoded = DecodeTransferText(body, enc);
                if (string.IsNullOrEmpty(html)) html = decoded;
            }
            else if ((mimeOnly == "text/plain" || string.IsNullOrEmpty(mimeOnly)) && !isAtt && string.IsNullOrEmpty(cid))
            {
                string decoded = DecodeTransferText(body, enc);
                if (string.IsNullOrEmpty(plain)) plain = decoded;
            }
            else if (mimeOnly.StartsWith("image/") || isAtt || !string.IsNullOrEmpty(cid))
            {
                byte[] bytes = DecodeTransferBytes(body, enc);
                if (bytes != null && bytes.Length > 0)
                {
                    string fname = ExtractMimeParam(disp, "filename");
                    if (string.IsNullOrEmpty(fname)) fname = ExtractMimeParam(ct, "name");
                    if (string.IsNullOrEmpty(fname)) fname = !string.IsNullOrEmpty(cid) ? cid : "attachment.bin";
                    attachments.Add(new EmailAttachmentItem
                    {
                        AttachmentId = string.Empty,
                        FileName = DecodeMimeWord(fname),
                        MimeType = string.IsNullOrEmpty(mimeOnly) ? "application/octet-stream" : mimeOnly,
                        SizeBytes = bytes.Length,
                        ContentId = cid,
                        IsInline = isInline && !isAtt,
                        InlineData = bytes
                    });
                }
            }
        }

        private static string ExtractMimeParam(string headerVal, string paramName)
        {
            if (string.IsNullOrEmpty(headerVal)) return string.Empty;
            Match m = Regex.Match(headerVal, paramName + "\\s*=\\s*\"?([^\"\\r\\n;]+)\"?", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : string.Empty;
        }

        private static string DecodeTransferText(string data, string enc)
        {
            if (string.IsNullOrEmpty(data)) return string.Empty;
            if (enc == "base64")
            {
                byte[] raw = DecodeTransferBytes(data, enc);
                if (raw != null)
                {
                    try { return Encoding.UTF8.GetString(raw); } catch { }
                }
                return data;
            }
            if (enc == "quoted-printable") return DecodeQuotedPrintable(data);
            return data;
        }

        private static byte[] DecodeTransferBytes(string data, string enc)
        {
            if (string.IsNullOrEmpty(data)) return null;
            try
            {
                if (enc == "base64")
                {
                    string clean = Regex.Replace(data, "\\s+", "");
                    return Convert.FromBase64String(clean);
                }
                return Encoding.UTF8.GetBytes(enc == "quoted-printable" ? DecodeQuotedPrintable(data) : data);
            }
            catch { return null; }
        }

        private static string ExtractHeader(string raw, string name)
        {
            Match m = Regex.Match(raw, "^" + name + ":\\s*(.+?)(?=\\r?\\n[^ \\t]|\\r?\\n\\r?\\n|$)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline);
            if (!m.Success) return string.Empty;
            return Regex.Replace(m.Groups[1].Value, "\\r?\\n[ \\t]+", " ").Trim();
        }

        private static string DecodeMimeWord(string input)
        {
            if (string.IsNullOrEmpty(input) || input.IndexOf("=?") < 0) return input ?? string.Empty;
            return Regex.Replace(input, "=\\?([^?]+)\\?([BbQq])\\?([^?]+)\\?=", delegate (Match m)
            {
                try
                {
                    string enc = m.Groups[2].Value.ToUpperInvariant();
                    string data = m.Groups[3].Value;
                    if (enc == "B")
                    {
                        byte[] bytes = Convert.FromBase64String(data);
                        return Encoding.UTF8.GetString(bytes);
                    }
                    else
                    {
                        return DecodeQuotedPrintable(data.Replace('_', ' '));
                    }
                }
                catch { return m.Value; }
            });
        }

        private static string DecodeQuotedPrintable(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            string s = input.Replace("=\r\n", string.Empty).Replace("=\n", string.Empty);
            return Regex.Replace(s, "=([0-9A-Fa-f]{2})", delegate (Match m)
            {
                try
                {
                    byte b = Convert.ToByte(m.Groups[1].Value, 16);
                    return ((char)b).ToString();
                }
                catch { return m.Value; }
            });
        }

        private static string StripHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string s = Regex.Replace(html, "<script[^>]*>[\\s\\S]*?</script>", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<style[^>]*>[\\s\\S]*?</style>", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<[^>]+>", " ");
            s = System.Net.WebUtility.HtmlDecode(s);
            return Regex.Replace(s, "\\s+", " ").Trim();
        }

        private static string MapImapFolder(AccountConfig acc, string folder)
        {
            if (string.IsNullOrEmpty(folder) || folder == "INBOX") return "INBOX";
            if (folder == "SENT")
            {
                if (acc.Provider == "GmailImap") return "[Gmail]/Sent Mail";
                if (acc.Provider == "YahooImap") return "Sent";
                return "Sent Messages";
            }
            if (folder == "TRASH")
            {
                if (acc.Provider == "GmailImap") return "[Gmail]/Trash";
                return "Trash";
            }
            if (folder == "DRAFTS")
            {
                if (acc.Provider == "GmailImap") return "[Gmail]/Drafts";
                return "Drafts";
            }
            return "INBOX";
        }

        private static void AddAddresses(List<string> list, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string[] parts = raw.Split(new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string a = parts[i].Trim();
                int lt = a.IndexOf('<');
                int gt = a.IndexOf('>');
                if (lt >= 0 && gt > lt) a = a.Substring(lt + 1, gt - lt - 1).Trim();
                if (!string.IsNullOrEmpty(a)) list.Add(a);
            }
        }

        private static string EscapeImap(string s)
        {
            return (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
