using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MetroWorkspaceW10M.Models;
using Windows.Data.Json;

namespace MetroWorkspaceW10M.Services
{
    public class MsDeviceCodeResult
    {
        public bool Success { get; set; }
        public string DeviceCode { get; set; }
        public string UserCode { get; set; }
        public string VerificationUri { get; set; }
        public string Message { get; set; }
        public int IntervalSeconds { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class MsTokenResult
    {
        public bool Success { get; set; }
        public bool Pending { get; set; }
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        public int ExpiresInSeconds { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class MicrosoftGraphService
    {
        private const string Scopes = "offline_access User.Read Mail.ReadWrite Mail.Send Contacts.Read Calendars.ReadWrite Tasks.ReadWrite Files.ReadWrite Notes.ReadWrite";
        private static readonly HttpClient _http = CreateClient();

        private static HttpClient CreateClient()
        {
            HttpClient c = new HttpClient();
            c.Timeout = TimeSpan.FromSeconds(45);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("MetroWorkspaceW10M/0.0.8");
            return c;
        }

        public async Task<MsDeviceCodeResult> StartDeviceCodeAsync(string clientId)
        {
            MsDeviceCodeResult res = new MsDeviceCodeResult();
            if (string.IsNullOrWhiteSpace(clientId))
            {
                res.ErrorMessage = "Enter a Microsoft Entra / Azure Client ID in Settings -> OAuth Credentials first.";
                return res;
            }
            try
            {
                List<KeyValuePair<string, string>> form = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("client_id", clientId.Trim()),
                    new KeyValuePair<string, string>("scope", Scopes)
                };

                using (HttpResponseMessage resp = await _http.PostAsync("https://login.microsoftonline.com/common/oauth2/v2.0/devicecode", new FormUrlEncodedContent(form)))
                {
                    string body = await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode)
                    {
                        res.ErrorMessage = "Device code failed (" + (int)resp.StatusCode + "): " + TrimErr(body);
                        return res;
                    }
                    JsonObject jo = JsonObject.Parse(body);
                    res.DeviceCode = GetStr(jo, "device_code", string.Empty);
                    res.UserCode = GetStr(jo, "user_code", string.Empty);
                    res.VerificationUri = GetStr(jo, "verification_uri", "https://microsoft.com/devicelogin");
                    res.Message = GetStr(jo, "message", string.Empty);
                    res.IntervalSeconds = GetInt(jo, "interval", 5);
                    res.Success = !string.IsNullOrEmpty(res.DeviceCode);
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = "Device code error: " + ex.Message;
                return res;
            }
        }

        public async Task<MsTokenResult> PollDeviceTokenAsync(string clientId, string deviceCode)
        {
            MsTokenResult res = new MsTokenResult();
            try
            {
                List<KeyValuePair<string, string>> form = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("grant_type", "urn:ietf:params:oauth:grant-type:device_code"),
                    new KeyValuePair<string, string>("client_id", (clientId ?? string.Empty).Trim()),
                    new KeyValuePair<string, string>("device_code", deviceCode ?? string.Empty)
                };

                using (HttpResponseMessage resp = await _http.PostAsync("https://login.microsoftonline.com/common/oauth2/v2.0/token", new FormUrlEncodedContent(form)))
                {
                    string body = await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode)
                    {
                        if (body.IndexOf("authorization_pending", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            res.Pending = true;
                            res.ErrorMessage = "Waiting for sign-in approval on microsoft.com/devicelogin...";
                            return res;
                        }
                        res.ErrorMessage = "Microsoft sign-in failed: " + TrimErr(body);
                        return res;
                    }
                    JsonObject jo = JsonObject.Parse(body);
                    res.AccessToken = GetStr(jo, "access_token", string.Empty);
                    res.RefreshToken = GetStr(jo, "refresh_token", string.Empty);
                    res.ExpiresInSeconds = GetInt(jo, "expires_in", 3600);
                    res.Success = !string.IsNullOrEmpty(res.AccessToken);
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = "Token poll error: " + ex.Message;
                return res;
            }
        }

        public async Task<bool> EnsureValidTokenAsync(AccountConfig acc, string clientId)
        {
            if (acc == null) return false;
            if (!string.IsNullOrEmpty(acc.AccessToken) && acc.TokenExpiryUtcTicks > DateTime.UtcNow.AddMinutes(2).Ticks)
            {
                return true;
            }
            if (string.IsNullOrEmpty(acc.RefreshToken) || string.IsNullOrWhiteSpace(clientId))
            {
                return !string.IsNullOrEmpty(acc.AccessToken);
            }

            try
            {
                List<KeyValuePair<string, string>> form = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("client_id", clientId.Trim()),
                    new KeyValuePair<string, string>("grant_type", "refresh_token"),
                    new KeyValuePair<string, string>("refresh_token", acc.RefreshToken),
                    new KeyValuePair<string, string>("scope", Scopes)
                };

                using (HttpResponseMessage resp = await _http.PostAsync("https://login.microsoftonline.com/common/oauth2/v2.0/token", new FormUrlEncodedContent(form)))
                {
                    if (!resp.IsSuccessStatusCode) return false;
                    string body = await resp.Content.ReadAsStringAsync();
                    JsonObject jo = JsonObject.Parse(body);
                    string tok = GetStr(jo, "access_token", string.Empty);
                    string refTok = GetStr(jo, "refresh_token", string.Empty);
                    int exp = GetInt(jo, "expires_in", 3600);
                    if (!string.IsNullOrEmpty(tok))
                    {
                        acc.AccessToken = tok;
                        if (!string.IsNullOrEmpty(refTok)) acc.RefreshToken = refTok;
                        acc.TokenExpiryUtcTicks = DateTime.UtcNow.AddSeconds(exp).Ticks;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public async Task<string> FetchUserEmailAsync(string accessToken)
        {
            try
            {
                string json = await GetJsonAsync("https://graph.microsoft.com/v1.0/me", accessToken);
                if (!string.IsNullOrEmpty(json))
                {
                    JsonObject jo = JsonObject.Parse(json);
                    string mail = GetStr(jo, "mail", string.Empty);
                    if (string.IsNullOrEmpty(mail)) mail = GetStr(jo, "userPrincipalName", string.Empty);
                    return mail;
                }
            }
            catch { }
            return string.Empty;
        }

        public async Task<List<MailMessageItem>> FetchMessagesAsync(AccountConfig acc, string clientId, string folder, string searchQuery, int maxResults)
        {
            List<MailMessageItem> list = new List<MailMessageItem>();
            if (!await EnsureValidTokenAsync(acc, clientId)) return list;

            bool unlimited = (maxResults <= 0);
            int targetCount = unlimited ? int.MaxValue : Math.Max(1, maxResults);
            int pageSize = unlimited ? 100 : Math.Min(100, targetCount);

            string graphFolder = MapFolderToGraph(folder);
            string nextUrl = string.IsNullOrEmpty(graphFolder)
                ? "https://graph.microsoft.com/v1.0/me/messages?$top=" + pageSize + "&$orderby=receivedDateTime desc"
                : "https://graph.microsoft.com/v1.0/me/mailFolders/" + graphFolder + "/messages?$top=" + pageSize + "&$orderby=receivedDateTime desc";

            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                nextUrl = "https://graph.microsoft.com/v1.0/me/messages?$top=" + pageSize + "&$search=\"" + Uri.EscapeDataString(searchQuery.Trim()) + "\"";
            }

            int currentYear = DateTime.Now.Year;
            while (!string.IsNullOrEmpty(nextUrl) && list.Count < targetCount)
            {
                if (!await EnsureValidTokenAsync(acc, clientId)) break;

                string json = await GetJsonAsync(nextUrl, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) break;

                JsonObject root = JsonObject.Parse(json);
                if (root.ContainsKey("value") && root["value"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["value"].GetArray();
                    for (int i = 0; i < arr.Count && list.Count < targetCount; i++)
                    {
                        JsonObject m = arr[i].GetObject();
                        MailMessageItem item = new MailMessageItem
                        {
                            Uid = GetStr(m, "id", string.Empty),
                            AccountId = acc.Id,
                            AccountEmail = acc.Email,
                            AccountColor = acc.ColorHex,
                            Folder = string.IsNullOrEmpty(folder) ? "INBOX" : folder,
                            Subject = GetStr(m, "subject", "(No subject)"),
                            Snippet = GetStr(m, "bodyPreview", string.Empty),
                            IsRead = GetBool(m, "isRead", false),
                            HasAttachments = GetBool(m, "hasAttachments", false)
                        };

                        if (m.ContainsKey("flag") && m["flag"].ValueType == JsonValueType.Object)
                        {
                            string fs = GetStr(m["flag"].GetObject(), "flagStatus", string.Empty);
                            item.IsStarred = string.Equals(fs, "flagged", StringComparison.OrdinalIgnoreCase);
                        }

                        if (m.ContainsKey("from") && m["from"].ValueType == JsonValueType.Object)
                        {
                            JsonObject fr = m["from"].GetObject();
                            if (fr.ContainsKey("emailAddress") && fr["emailAddress"].ValueType == JsonValueType.Object)
                            {
                                JsonObject ea = fr["emailAddress"].GetObject();
                                string n = GetStr(ea, "name", string.Empty);
                                string a = GetStr(ea, "address", string.Empty);
                                item.From = string.IsNullOrWhiteSpace(n) ? a : (n + " <" + a + ">");
                            }
                        }

                        string recv = GetStr(m, "receivedDateTime", string.Empty);
                        DateTimeOffset dto;
                        if (DateTimeOffset.TryParse(recv, out dto))
                        {
                            item.DateUtcTicks = dto.UtcTicks;
                            DateTimeOffset loc = dto.ToLocalTime();
                            if (loc.Date == DateTime.Now.Date) item.DateText = loc.ToString("h:mm tt");
                            else if (loc.Year == currentYear) item.DateText = loc.ToString("MMM d");
                            else item.DateText = loc.ToString("dd/MM/yy");
                        }

                        if (m.ContainsKey("body") && m["body"].ValueType == JsonValueType.Object)
                        {
                            JsonObject b = m["body"].GetObject();
                            string ctype = GetStr(b, "contentType", "text");
                            string content = GetStr(b, "content", string.Empty);
                            if (string.Equals(ctype, "html", StringComparison.OrdinalIgnoreCase))
                            {
                                item.BodyHtml = content;
                                item.BodyText = StripHtml(content);
                            }
                            else
                            {
                                item.BodyText = content;
                            }
                        }

                        list.Add(item);
                    }
                }

                nextUrl = GetStr(root, "@odata.nextLink", string.Empty);
            }
            return list;
        }

        private static JsonObject BuildGraphMessageObject(string to, string cc, string bcc, string subject, string body, List<EmailAttachmentItem> attachments)
        {
            JsonObject msg = new JsonObject();
            msg["subject"] = JsonValue.CreateStringValue(subject ?? string.Empty);

            JsonObject bodyObj = new JsonObject();
            bodyObj["contentType"] = JsonValue.CreateStringValue("Text");
            bodyObj["content"] = JsonValue.CreateStringValue(body ?? string.Empty);
            msg["body"] = bodyObj;

            if (!string.IsNullOrWhiteSpace(to)) msg["toRecipients"] = BuildRecipientsArray(to);
            if (!string.IsNullOrWhiteSpace(cc)) msg["ccRecipients"] = BuildRecipientsArray(cc);
            if (!string.IsNullOrWhiteSpace(bcc)) msg["bccRecipients"] = BuildRecipientsArray(bcc);

            if (attachments != null && attachments.Count > 0)
            {
                JsonArray attArr = new JsonArray();
                for (int i = 0; i < attachments.Count; i++)
                {
                    EmailAttachmentItem att = attachments[i];
                    if (att == null || att.InlineData == null || att.InlineData.Length == 0) continue;
                    JsonObject ao = new JsonObject();
                    ao["@odata.type"] = JsonValue.CreateStringValue("#microsoft.graph.fileAttachment");
                    ao["name"] = JsonValue.CreateStringValue(att.FileName ?? "attachment.bin");
                    ao["contentType"] = JsonValue.CreateStringValue(string.IsNullOrWhiteSpace(att.MimeType) ? "application/octet-stream" : att.MimeType);
                    ao["contentBytes"] = JsonValue.CreateStringValue(Convert.ToBase64String(att.InlineData));
                    attArr.Add(ao);
                }
                if (attArr.Count > 0) msg["attachments"] = attArr;
            }
            return msg;
        }

        public async Task<string> SendMessageAsync(AccountConfig acc, string clientId, string to, string cc, string bcc, string subject, string body, List<EmailAttachmentItem> attachments)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired. Re-authenticate in Accounts.";

            JsonObject root = new JsonObject();
            root["message"] = BuildGraphMessageObject(to, cc, bcc, subject, body, attachments);
            root["saveToSentItems"] = JsonValue.CreateBooleanValue(true);

            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://graph.microsoft.com/v1.0/me/sendMail"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(root.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    if (resp.IsSuccessStatusCode) return string.Empty;
                    string err = await resp.Content.ReadAsStringAsync();
                    return "Outlook send failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                }
            }
        }

        public async Task<string> SaveDraftAsync(AccountConfig acc, string clientId, string to, string cc, string bcc, string subject, string body, List<EmailAttachmentItem> attachments)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired. Re-authenticate in Accounts.";

            JsonObject msg = BuildGraphMessageObject(to, cc, bcc, subject, body, attachments);
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://graph.microsoft.com/v1.0/me/messages"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(msg.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    if (resp.IsSuccessStatusCode) return string.Empty;
                    string err = await resp.Content.ReadAsStringAsync();
                    return "Outlook draft failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                }
            }
        }

        public async Task<bool> ArchiveMessageAsync(AccountConfig acc, string clientId, string msgId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return false;
            JsonObject payload = new JsonObject();
            payload["destinationId"] = JsonValue.CreateStringValue("archive");
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://graph.microsoft.com/v1.0/me/messages/" + Uri.EscapeDataString(msgId) + "/move"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<List<EmailAttachmentItem>> FetchAttachmentsAsync(AccountConfig acc, string clientId, string msgId)
        {
            List<EmailAttachmentItem> list = new List<EmailAttachmentItem>();
            if (!await EnsureValidTokenAsync(acc, clientId)) return list;
            try
            {
                string url = "https://graph.microsoft.com/v1.0/me/messages/" + Uri.EscapeDataString(msgId) + "/attachments";
                string json = await GetJsonAsync(url, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) return list;
                JsonObject root = JsonObject.Parse(json);
                if (!root.ContainsKey("value") || root["value"].ValueType != JsonValueType.Array) return list;
                JsonArray arr = root["value"].GetArray();
                for (int i = 0; i < arr.Count; i++)
                {
                    JsonObject ao = arr[i].GetObject();
                    string cb = GetStr(ao, "contentBytes", string.Empty);
                    byte[] raw = null;
                    if (!string.IsNullOrEmpty(cb))
                    {
                        try { raw = Convert.FromBase64String(cb); } catch { }
                    }
                    string cid = GetStr(ao, "contentId", string.Empty).Trim().Trim('<', '>').Trim();
                    bool isInl = GetBool(ao, "isInline", false) || !string.IsNullOrEmpty(cid);
                    list.Add(new EmailAttachmentItem
                    {
                        AttachmentId = GetStr(ao, "id", string.Empty),
                        FileName = GetStr(ao, "name", "attachment.bin"),
                        MimeType = GetStr(ao, "contentType", "application/octet-stream"),
                        SizeBytes = GetLong(ao, "size", raw != null ? raw.Length : 0),
                        ContentId = cid,
                        IsInline = isInl,
                        InlineData = raw
                    });
                }
            }
            catch { }
            return list;
        }

        public async Task<bool> UpdateMessageFlagsAsync(AccountConfig acc, string clientId, string msgId, bool? isRead, bool? isStarred)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return false;
            JsonObject payload = new JsonObject();
            if (isRead.HasValue) payload["isRead"] = JsonValue.CreateBooleanValue(isRead.Value);
            if (isStarred.HasValue)
            {
                JsonObject fl = new JsonObject();
                fl["flagStatus"] = JsonValue.CreateStringValue(isStarred.Value ? "flagged" : "notFlagged");
                payload["flag"] = fl;
            }

            using (HttpRequestMessage req = new HttpRequestMessage(new HttpMethod("PATCH"), "https://graph.microsoft.com/v1.0/me/messages/" + Uri.EscapeDataString(msgId)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<bool> DeleteMessageAsync(AccountConfig acc, string clientId, string msgId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return false;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, "https://graph.microsoft.com/v1.0/me/messages/" + Uri.EscapeDataString(msgId)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<string> CreateContactAsync(AccountConfig acc, string clientId, string name, string email, string phone, string company)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired.";
            try
            {
                JsonObject payload = new JsonObject();
                payload["givenName"] = JsonValue.CreateStringValue(name ?? string.Empty);
                payload["displayName"] = JsonValue.CreateStringValue(name ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(phone)) payload["mobilePhone"] = JsonValue.CreateStringValue(phone.Trim());
                if (!string.IsNullOrWhiteSpace(company)) payload["companyName"] = JsonValue.CreateStringValue(company.Trim());
                if (!string.IsNullOrWhiteSpace(email))
                {
                    JsonArray emails = new JsonArray();
                    JsonObject eObj = new JsonObject();
                    eObj["address"] = JsonValue.CreateStringValue(email.Trim());
                    emails.Add(eObj);
                    payload["emailAddresses"] = emails;
                }
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://graph.microsoft.com/v1.0/me/contacts"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                    req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await _http.SendAsync(req))
                    {
                        if (resp.IsSuccessStatusCode) return string.Empty;
                        string err = await resp.Content.ReadAsStringAsync();
                        return "Outlook contact failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                    }
                }
            }
            catch (Exception ex) { return "Outlook contact error: " + ex.Message; }
        }

        public async Task<bool> DeleteContactAsync(AccountConfig acc, string clientId, string contactId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return false;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, "https://graph.microsoft.com/v1.0/me/contacts/" + Uri.EscapeDataString(contactId)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req)) { return resp.IsSuccessStatusCode; }
            }
        }

        public async Task<List<ContactItem>> FetchContactsAsync(AccountConfig acc, string clientId)
        {
            List<ContactItem> list = new List<ContactItem>();
            if (!await EnsureValidTokenAsync(acc, clientId)) return list;

            string nextUrl = "https://graph.microsoft.com/v1.0/me/contacts?$top=500";
            while (!string.IsNullOrEmpty(nextUrl))
            {
                if (!await EnsureValidTokenAsync(acc, clientId)) break;

                string json = await GetJsonAsync(nextUrl, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) break;

                JsonObject root = JsonObject.Parse(json);
                if (root.ContainsKey("value") && root["value"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["value"].GetArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        JsonObject c = arr[i].GetObject();
                        ContactItem item = new ContactItem
                        {
                            Id = GetStr(c, "id", Guid.NewGuid().ToString("N")),
                            AccountId = acc.Id,
                            DisplayName = GetStr(c, "displayName", string.Empty),
                            Phone = GetStr(c, "mobilePhone", string.Empty),
                            Organization = GetStr(c, "companyName", string.Empty),
                            Source = "Outlook (" + acc.Email + ")"
                        };
                        if (c.ContainsKey("emailAddresses") && c["emailAddresses"].ValueType == JsonValueType.Array)
                        {
                            JsonArray emails = c["emailAddresses"].GetArray();
                            if (emails.Count > 0) item.Email = GetStr(emails[0].GetObject(), "address", string.Empty);
                        }
                        if (!string.IsNullOrWhiteSpace(item.DisplayName) || !string.IsNullOrWhiteSpace(item.Email))
                        {
                            if (string.IsNullOrWhiteSpace(item.DisplayName)) item.DisplayName = item.Email;
                            list.Add(item);
                        }
                    }
                }

                nextUrl = GetStr(root, "@odata.nextLink", string.Empty);
            }
            return list;
        }

        public async Task<List<CalendarEventItem>> FetchCalendarEventsAsync(AccountConfig acc, string clientId, int daysAhead)
        {
            List<CalendarEventItem> list = new List<CalendarEventItem>();
            if (!await EnsureValidTokenAsync(acc, clientId)) return list;

            string startIso = (daysAhead <= 0)
                ? DateTime.UtcNow.AddYears(-15).ToString("yyyy-MM-ddTHH:mm:ssZ")
                : DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ");
            string endIso = (daysAhead <= 0)
                ? DateTime.UtcNow.AddYears(10).ToString("yyyy-MM-ddTHH:mm:ssZ")
                : DateTime.UtcNow.AddDays(daysAhead).ToString("yyyy-MM-ddTHH:mm:ssZ");

            string nextUrl = "https://graph.microsoft.com/v1.0/me/calendarView?startDateTime=" + Uri.EscapeDataString(startIso)
                + "&endDateTime=" + Uri.EscapeDataString(endIso) + "&$top=250&$orderby=start/dateTime";

            int currentYear = DateTime.Now.Year;
            while (!string.IsNullOrEmpty(nextUrl))
            {
                if (!await EnsureValidTokenAsync(acc, clientId)) break;

                string json = await GetJsonAsync(nextUrl, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) break;

                JsonObject root = JsonObject.Parse(json);
                if (root.ContainsKey("value") && root["value"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["value"].GetArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        JsonObject ev = arr[i].GetObject();
                        CalendarEventItem item = new CalendarEventItem
                        {
                            Id = GetStr(ev, "id", Guid.NewGuid().ToString("N")),
                            AccountId = acc.Id,
                            Title = GetStr(ev, "subject", "(Untitled Event)"),
                            IsAllDay = GetBool(ev, "isAllDay", false),
                            Source = "Outlook",
                            ColorHex = acc.ColorHex
                        };
                        if (ev.ContainsKey("location") && ev["location"].ValueType == JsonValueType.Object)
                        {
                            item.Location = GetStr(ev["location"].GetObject(), "displayName", string.Empty);
                        }
                        if (ev.ContainsKey("start") && ev["start"].ValueType == JsonValueType.Object)
                        {
                            string dt = GetStr(ev["start"].GetObject(), "dateTime", string.Empty);
                            DateTime d;
                            if (DateTime.TryParse(dt, out d))
                            {
                                DateTime local = DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime();
                                item.StartUtcTicks = DateTime.SpecifyKind(d, DateTimeKind.Utc).Ticks;
                                if (item.IsAllDay)
                                {
                                    item.StartText = ((local.Year == currentYear) ? local.ToString("ddd, MMM d") : local.ToString("ddd, MMM d, yyyy")) + " (All Day)";
                                }
                                else
                                {
                                    item.StartText = (local.Year == currentYear)
                                        ? local.ToString("ddd, MMM d  h:mm tt")
                                        : local.ToString("ddd, MMM d, yyyy  h:mm tt");
                                }
                            }
                        }
                        list.Add(item);
                    }
                }

                nextUrl = GetStr(root, "@odata.nextLink", string.Empty);
            }
            return list;
        }

        public async Task<bool> DeleteCalendarEventAsync(AccountConfig acc, string clientId, string eventId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return false;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, "https://graph.microsoft.com/v1.0/me/events/" + Uri.EscapeDataString(eventId)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<string> CreateCalendarEventAsync(AccountConfig acc, string clientId, string title, DateTime startLocal, int durationMinutes, string location, bool allDay)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired.";
            try
            {
                JsonObject ev = new JsonObject();
                ev["subject"] = JsonValue.CreateStringValue(title ?? "(Untitled Event)");
                ev["isAllDay"] = JsonValue.CreateBooleanValue(allDay);

                DateTime startUtc = allDay ? startLocal.Date : startLocal.ToUniversalTime();
                DateTime endUtc = allDay ? startLocal.Date.AddDays(1) : startUtc.AddMinutes(Math.Max(15, durationMinutes));

                JsonObject startObj = new JsonObject();
                startObj["dateTime"] = JsonValue.CreateStringValue(startUtc.ToString("yyyy-MM-ddTHH:mm:ss"));
                startObj["timeZone"] = JsonValue.CreateStringValue("UTC");
                ev["start"] = startObj;

                JsonObject endObj = new JsonObject();
                endObj["dateTime"] = JsonValue.CreateStringValue(endUtc.ToString("yyyy-MM-ddTHH:mm:ss"));
                endObj["timeZone"] = JsonValue.CreateStringValue("UTC");
                ev["end"] = endObj;

                if (!string.IsNullOrWhiteSpace(location))
                {
                    JsonObject loc = new JsonObject();
                    loc["displayName"] = JsonValue.CreateStringValue(location.Trim());
                    ev["location"] = loc;
                }

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://graph.microsoft.com/v1.0/me/events"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                    req.Content = new StringContent(ev.Stringify(), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await _http.SendAsync(req))
                    {
                        if (resp.IsSuccessStatusCode) return string.Empty;
                        string err = await resp.Content.ReadAsStringAsync();
                        return "Outlook Calendar failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                    }
                }
            }
            catch (Exception ex)
            {
                return "Outlook Calendar error: " + ex.Message;
            }
        }

        // ==================== MICROSOFT TO DO (Tasks.ReadWrite) ====================
        private async Task<string> GetDefaultTodoListIdAsync(AccountConfig acc)
        {
            string json = await GetJsonAsync("https://graph.microsoft.com/v1.0/me/todo/lists?$top=50", acc.AccessToken);
            if (string.IsNullOrEmpty(json)) return string.Empty;

            JsonObject root = JsonObject.Parse(json);
            if (!root.ContainsKey("value") || root["value"].ValueType != JsonValueType.Array) return string.Empty;

            JsonArray arr = root["value"].GetArray();
            string fallbackId = string.Empty;
            for (int i = 0; i < arr.Count; i++)
            {
                JsonObject l = arr[i].GetObject();
                string id = GetStr(l, "id", string.Empty);
                string wellKnown = GetStr(l, "wellknownListName", string.Empty);
                if (string.IsNullOrEmpty(fallbackId)) fallbackId = id;
                if (string.Equals(wellKnown, "defaultList", StringComparison.OrdinalIgnoreCase))
                {
                    return id;
                }
            }
            return fallbackId;
        }

        public async Task<List<TaskItem>> FetchTodoTasksAsync(AccountConfig acc, string clientId)
        {
            List<TaskItem> list = new List<TaskItem>();
            if (!await EnsureValidTokenAsync(acc, clientId)) return list;

            List<string> listIds = new List<string>();
            string listsNextUrl = "https://graph.microsoft.com/v1.0/me/todo/lists?$top=100";
            while (!string.IsNullOrEmpty(listsNextUrl))
            {
                if (!await EnsureValidTokenAsync(acc, clientId)) break;

                string lJson = await GetJsonAsync(listsNextUrl, acc.AccessToken);
                if (string.IsNullOrEmpty(lJson)) break;

                JsonObject lRoot = JsonObject.Parse(lJson);
                if (lRoot.ContainsKey("value") && lRoot["value"].ValueType == JsonValueType.Array)
                {
                    JsonArray lArr = lRoot["value"].GetArray();
                    for (int i = 0; i < lArr.Count; i++)
                    {
                        string lid = GetStr(lArr[i].GetObject(), "id", string.Empty);
                        if (!string.IsNullOrEmpty(lid)) listIds.Add(lid);
                    }
                }
                listsNextUrl = GetStr(lRoot, "@odata.nextLink", string.Empty);
            }

            for (int li = 0; li < listIds.Count; li++)
            {
                string listId = listIds[li];
                string nextUrl = "https://graph.microsoft.com/v1.0/me/todo/lists/" + Uri.EscapeDataString(listId) + "/tasks?$top=100";
                while (!string.IsNullOrEmpty(nextUrl))
                {
                    if (!await EnsureValidTokenAsync(acc, clientId)) break;

                    string json = await GetJsonAsync(nextUrl, acc.AccessToken);
                    if (string.IsNullOrEmpty(json)) break;

                    JsonObject root = JsonObject.Parse(json);
                    if (root.ContainsKey("value") && root["value"].ValueType == JsonValueType.Array)
                    {
                        JsonArray arr = root["value"].GetArray();
                        for (int i = 0; i < arr.Count; i++)
                        {
                            JsonObject tk = arr[i].GetObject();
                            string status = GetStr(tk, "status", "notStarted");
                            string dueText = string.Empty;
                            if (tk.ContainsKey("dueDateTime") && tk["dueDateTime"].ValueType == JsonValueType.Object)
                            {
                                string rawDue = GetStr(tk["dueDateTime"].GetObject(), "dateTime", string.Empty);
                                DateTime d;
                                if (DateTime.TryParse(rawDue, out d)) dueText = d.ToString("MMM d");
                            }
                            list.Add(new TaskItem
                            {
                                Id = GetStr(tk, "id", Guid.NewGuid().ToString("N")),
                                AccountId = acc.Id,
                                ListId = listId,
                                Title = GetStr(tk, "title", string.Empty),
                                DueText = dueText,
                                IsCompleted = string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase),
                                Source = "Microsoft To Do"
                            });
                        }
                    }

                    nextUrl = GetStr(root, "@odata.nextLink", string.Empty);
                }
            }
            return list;
        }

        public async Task<string> AddTodoTaskAsync(AccountConfig acc, string clientId, string title, string dueDateYyyyMmDd)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired.";
            try
            {
                string listId = await GetDefaultTodoListIdAsync(acc);
                if (string.IsNullOrEmpty(listId)) return "Could not locate Microsoft To Do default list.";

                JsonObject payload = new JsonObject();
                payload["title"] = JsonValue.CreateStringValue(title ?? string.Empty);
                DateTime dueDt;
                if (!string.IsNullOrWhiteSpace(dueDateYyyyMmDd) && DateTime.TryParse(dueDateYyyyMmDd.Trim(), out dueDt))
                {
                    JsonObject dObj = new JsonObject();
                    dObj["dateTime"] = JsonValue.CreateStringValue(dueDt.ToString("yyyy-MM-dd") + "T00:00:00");
                    dObj["timeZone"] = JsonValue.CreateStringValue("UTC");
                    payload["dueDateTime"] = dObj;
                }

                string url = "https://graph.microsoft.com/v1.0/me/todo/lists/" + Uri.EscapeDataString(listId) + "/tasks";
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                    req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await _http.SendAsync(req))
                    {
                        if (resp.IsSuccessStatusCode) return string.Empty;
                        string err = await resp.Content.ReadAsStringAsync();
                        return "Microsoft To Do failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                    }
                }
            }
            catch (Exception ex)
            {
                return "Microsoft To Do error: " + ex.Message;
            }
        }

        public async Task<bool> DeleteTodoTaskAsync(AccountConfig acc, string clientId, TaskItem task)
        {
            if (task == null || string.IsNullOrEmpty(task.ListId) || string.IsNullOrEmpty(task.Id)) return false;
            if (!await EnsureValidTokenAsync(acc, clientId)) return false;
            string url = "https://graph.microsoft.com/v1.0/me/todo/lists/" + Uri.EscapeDataString(task.ListId)
                + "/tasks/" + Uri.EscapeDataString(task.Id);
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, url))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<bool> ToggleTodoTaskAsync(AccountConfig acc, string clientId, TaskItem task)
        {
            if (task == null || string.IsNullOrEmpty(task.ListId) || string.IsNullOrEmpty(task.Id)) return false;
            if (!await EnsureValidTokenAsync(acc, clientId)) return false;

            JsonObject payload = new JsonObject();
            payload["status"] = JsonValue.CreateStringValue(task.IsCompleted ? "completed" : "notStarted");

            string url = "https://graph.microsoft.com/v1.0/me/todo/lists/" + Uri.EscapeDataString(task.ListId)
                + "/tasks/" + Uri.EscapeDataString(task.Id);
            using (HttpRequestMessage req = new HttpRequestMessage(new HttpMethod("PATCH"), url))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        // ==================== ONEDRIVE FILES (Files.ReadWrite) ====================
        public async Task<List<OneDriveItem>> FetchOneDriveItemsAsync(AccountConfig acc, string clientId, string folderId)
        {
            List<OneDriveItem> list = new List<OneDriveItem>();
            if (!await EnsureValidTokenAsync(acc, clientId)) return list;

            string nextUrl = string.IsNullOrWhiteSpace(folderId)
                ? "https://graph.microsoft.com/v1.0/me/drive/root/children?$top=200&$orderby=name"
                : "https://graph.microsoft.com/v1.0/me/drive/items/" + Uri.EscapeDataString(folderId) + "/children?$top=200&$orderby=name";

            while (!string.IsNullOrEmpty(nextUrl))
            {
                if (!await EnsureValidTokenAsync(acc, clientId)) break;

                string json = await GetJsonAsync(nextUrl, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) break;

                JsonObject root = JsonObject.Parse(json);
                if (root.ContainsKey("value") && root["value"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["value"].GetArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        JsonObject it = arr[i].GetObject();
                        bool isFolder = it.ContainsKey("folder") && it["folder"].ValueType == JsonValueType.Object;
                        long size = GetLong(it, "size", 0);
                        string modRaw = GetStr(it, "lastModifiedDateTime", string.Empty);
                        string modText = string.Empty;
                        DateTimeOffset dto;
                        if (DateTimeOffset.TryParse(modRaw, out dto))
                        {
                            modText = dto.ToLocalTime().ToString("MMM d, yyyy");
                        }
                        string parentId = string.Empty;
                        if (it.ContainsKey("parentReference") && it["parentReference"].ValueType == JsonValueType.Object)
                        {
                            parentId = GetStr(it["parentReference"].GetObject(), "id", string.Empty);
                        }

                        list.Add(new OneDriveItem
                        {
                            Id = GetStr(it, "id", string.Empty),
                            AccountId = acc.Id,
                            Name = GetStr(it, "name", "(Unnamed)"),
                            IsFolder = isFolder,
                            SizeBytes = size,
                            SizeText = isFolder ? "FOLDER" : FormatFileSize(size),
                            ModifiedText = modText,
                            ParentId = parentId,
                            WebUrl = GetStr(it, "webUrl", string.Empty)
                        });
                    }
                }

                nextUrl = GetStr(root, "@odata.nextLink", string.Empty);
            }

            // Sort folders first, then alphabetical
            list.Sort(delegate (OneDriveItem a, OneDriveItem b)
            {
                if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        public async Task<string> CreateOneDriveFolderAsync(AccountConfig acc, string clientId, string parentFolderId, string folderName)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired.";
            if (string.IsNullOrWhiteSpace(folderName)) return "Enter a folder name.";

            try
            {
                string url = string.IsNullOrWhiteSpace(parentFolderId)
                    ? "https://graph.microsoft.com/v1.0/me/drive/root/children"
                    : "https://graph.microsoft.com/v1.0/me/drive/items/" + Uri.EscapeDataString(parentFolderId) + "/children";

                JsonObject payload = new JsonObject();
                payload["name"] = JsonValue.CreateStringValue(folderName.Trim());
                payload["folder"] = new JsonObject();
                payload["@microsoft.graph.conflictBehavior"] = JsonValue.CreateStringValue("rename");

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                    req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await _http.SendAsync(req))
                    {
                        if (resp.IsSuccessStatusCode) return string.Empty;
                        string err = await resp.Content.ReadAsStringAsync();
                        return "Create folder failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                    }
                }
            }
            catch (Exception ex)
            {
                return "Create folder error: " + ex.Message;
            }
        }

        public async Task<string> UploadFileToOneDriveAsync(AccountConfig acc, string clientId, string parentFolderId, string fileName, byte[] data)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired.";
            if (data == null || data.Length == 0) return "Selected file is empty.";

            try
            {
                string safeName = Uri.EscapeDataString(fileName);
                // Simple upload for files <= 4 MB
                if (data.Length <= 4 * 1024 * 1024)
                {
                    string url = string.IsNullOrWhiteSpace(parentFolderId)
                        ? "https://graph.microsoft.com/v1.0/me/drive/root:/" + safeName + ":/content"
                        : "https://graph.microsoft.com/v1.0/me/drive/items/" + Uri.EscapeDataString(parentFolderId) + ":/" + safeName + ":/content";

                    using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Put, url))
                    {
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                        req.Content = new ByteArrayContent(data);
                        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                        using (HttpResponseMessage resp = await _http.SendAsync(req))
                        {
                            if (resp.IsSuccessStatusCode) return string.Empty;
                            string err = await resp.Content.ReadAsStringAsync();
                            return "OneDrive upload failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                        }
                    }
                }

                // Chunked resumable upload session for large Lumia photos / files (> 4 MB)
                string sessionUrl = string.IsNullOrWhiteSpace(parentFolderId)
                    ? "https://graph.microsoft.com/v1.0/me/drive/root:/" + safeName + ":/createUploadSession"
                    : "https://graph.microsoft.com/v1.0/me/drive/items/" + Uri.EscapeDataString(parentFolderId) + ":/" + safeName + ":/createUploadSession";

                string uploadUrl = string.Empty;
                using (HttpRequestMessage sReq = new HttpRequestMessage(HttpMethod.Post, sessionUrl))
                {
                    sReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                    sReq.Content = new StringContent("{\"item\":{\"@microsoft.graph.conflictBehavior\":\"rename\"}}", Encoding.UTF8, "application/json");
                    using (HttpResponseMessage sResp = await _http.SendAsync(sReq))
                    {
                        string sBody = await sResp.Content.ReadAsStringAsync();
                        if (!sResp.IsSuccessStatusCode)
                        {
                            return "Upload session failed (" + (int)sResp.StatusCode + "): " + TrimErr(sBody);
                        }
                        JsonObject sJo = JsonObject.Parse(sBody);
                        uploadUrl = GetStr(sJo, "uploadUrl", string.Empty);
                    }
                }

                if (string.IsNullOrEmpty(uploadUrl)) return "OneDrive did not return an upload URL.";

                int chunkSize = 327680 * 10; // 3.2 MB (multiple of 320 KiB required by Graph)
                int offset = 0;
                while (offset < data.Length)
                {
                    int len = Math.Min(chunkSize, data.Length - offset);
                    byte[] slice = new byte[len];
                    Buffer.BlockCopy(data, offset, slice, 0, len);

                    using (HttpRequestMessage cReq = new HttpRequestMessage(HttpMethod.Put, uploadUrl))
                    {
                        cReq.Content = new ByteArrayContent(slice);
                        cReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                        cReq.Content.Headers.ContentRange = new ContentRangeHeaderValue(offset, offset + len - 1, data.Length);
                        using (HttpResponseMessage cResp = await _http.SendAsync(cReq))
                        {
                            if (!cResp.IsSuccessStatusCode)
                            {
                                string cErr = await cResp.Content.ReadAsStringAsync();
                                return "Chunk upload failed (" + (int)cResp.StatusCode + "): " + TrimErr(cErr);
                            }
                        }
                    }
                    offset += len;
                }
                return string.Empty;
            }
            catch (Exception ex)
            {
                return "OneDrive upload error: " + ex.Message;
            }
        }

        public async Task<bool> DeleteOneDriveItemAsync(AccountConfig acc, string clientId, string itemId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return false;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, "https://graph.microsoft.com/v1.0/me/drive/items/" + Uri.EscapeDataString(itemId)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req)) { return resp.IsSuccessStatusCode; }
            }
        }

        public async Task<bool> DeleteOneNotePageAsync(AccountConfig acc, string clientId, string pageId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return false;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, "https://graph.microsoft.com/v1.0/me/onenote/pages/" + Uri.EscapeDataString(pageId)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req)) { return resp.IsSuccessStatusCode; }
            }
        }

        public async Task<byte[]> DownloadOneDriveFileAsync(AccountConfig acc, string clientId, string itemId, bool asPdf)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return null;
            try
            {
                string url = "https://graph.microsoft.com/v1.0/me/drive/items/" + Uri.EscapeDataString(itemId) + "/content"
                    + (asPdf ? "?format=pdf" : string.Empty);
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                    using (HttpResponseMessage resp = await _http.SendAsync(req))
                    {
                        if (!resp.IsSuccessStatusCode) return null;
                        return await resp.Content.ReadAsByteArrayAsync();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        // ==================== ONENOTE NOTES (Notes.ReadWrite) ====================
        public async Task<List<NoteItem>> FetchOneNotePagesAsync(AccountConfig acc, string clientId)
        {
            List<NoteItem> list = new List<NoteItem>();
            if (!await EnsureValidTokenAsync(acc, clientId)) return list;

            string nextUrl = "https://graph.microsoft.com/v1.0/me/onenote/pages?$top=100&$orderby=lastModifiedDateTime desc";
            while (!string.IsNullOrEmpty(nextUrl))
            {
                if (!await EnsureValidTokenAsync(acc, clientId)) break;

                string json = await GetJsonAsync(nextUrl, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) break;

                JsonObject root = JsonObject.Parse(json);
                if (root.ContainsKey("value") && root["value"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["value"].GetArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        JsonObject p = arr[i].GetObject();
                        string sectionName = "OneNote";
                        if (p.ContainsKey("parentSection") && p["parentSection"].ValueType == JsonValueType.Object)
                        {
                            sectionName = GetStr(p["parentSection"].GetObject(), "displayName", "OneNote");
                        }
                        string modRaw = GetStr(p, "lastModifiedDateTime", string.Empty);
                        string modText = string.Empty;
                        DateTimeOffset dto;
                        if (DateTimeOffset.TryParse(modRaw, out dto))
                        {
                            modText = dto.ToLocalTime().ToString("MMM d, h:mm tt");
                        }
                        list.Add(new NoteItem
                        {
                            Id = GetStr(p, "id", Guid.NewGuid().ToString("N")),
                            AccountId = acc.Id,
                            Title = GetStr(p, "title", "(Untitled Note)"),
                            SectionName = sectionName,
                            ModifiedText = modText,
                            Source = "OneNote"
                        });
                    }
                }

                nextUrl = GetStr(root, "@odata.nextLink", string.Empty);
            }
            return list;
        }

        public async Task<string> FetchOneNotePageContentAsync(AccountConfig acc, string clientId, string pageId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired.";
            try
            {
                string url = "https://graph.microsoft.com/v1.0/me/onenote/pages/" + Uri.EscapeDataString(pageId) + "/content";
                string html = await GetJsonAsync(url, acc.AccessToken);
                if (string.IsNullOrEmpty(html)) return "(Empty note or unable to load OneNote content.)";
                return StripHtmlPreserveLines(html);
            }
            catch (Exception ex)
            {
                return "Failed to load note: " + ex.Message;
            }
        }

        public async Task<string> CreateOneNotePageAsync(AccountConfig acc, string clientId, string title, string bodyText)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired.";
            try
            {
                string secJson = await GetJsonAsync("https://graph.microsoft.com/v1.0/me/onenote/sections?$top=5", acc.AccessToken);
                if (string.IsNullOrEmpty(secJson)) return "No OneNote section found. Open OneNote once on web to initialize your default notebook.";

                JsonObject secRoot = JsonObject.Parse(secJson);
                if (!secRoot.ContainsKey("value") || secRoot["value"].ValueType != JsonValueType.Array) return "No OneNote section found.";
                JsonArray secArr = secRoot["value"].GetArray();
                if (secArr.Count == 0) return "No OneNote section found in your account.";

                string sectionId = GetStr(secArr[0].GetObject(), "id", string.Empty);
                if (string.IsNullOrEmpty(sectionId)) return "Invalid OneNote section ID.";

                string safeTitle = System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(title) ? "Metro Note" : title.Trim());
                string safeBody = System.Net.WebUtility.HtmlEncode(bodyText ?? string.Empty).Replace("\r\n", "<br/>").Replace("\n", "<br/>");
                string xhtml = "<!DOCTYPE html><html><head><title>" + safeTitle + "</title></head><body><p>" + safeBody + "</p></body></html>";

                string url = "https://graph.microsoft.com/v1.0/me/onenote/sections/" + Uri.EscapeDataString(sectionId) + "/pages";
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                    req.Content = new StringContent(xhtml, Encoding.UTF8, "application/xhtml+xml");
                    using (HttpResponseMessage resp = await _http.SendAsync(req))
                    {
                        if (resp.IsSuccessStatusCode) return string.Empty;
                        string err = await resp.Content.ReadAsStringAsync();
                        return "OneNote save failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                    }
                }
            }
            catch (Exception ex)
            {
                return "OneNote save error: " + ex.Message;
            }
        }

        private static JsonArray BuildRecipientsArray(string addresses)
        {
            JsonArray arr = new JsonArray();
            string[] parts = (addresses ?? string.Empty).Split(new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string addr = parts[i].Trim();
                if (string.IsNullOrEmpty(addr)) continue;
                JsonObject ea = new JsonObject();
                ea["address"] = JsonValue.CreateStringValue(addr);
                JsonObject rec = new JsonObject();
                rec["emailAddress"] = ea;
                arr.Add(rec);
            }
            return arr;
        }

        private static string MapFolderToGraph(string folder)
        {
            if (string.IsNullOrEmpty(folder) || folder == "INBOX") return "inbox";
            if (folder == "SENT") return "sentitems";
            if (folder == "DRAFTS") return "drafts";
            if (folder == "TRASH") return "deleteditems";
            return string.Empty;
        }

        private async Task<string> GetJsonAsync(string url, string accessToken)
        {
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    if (!resp.IsSuccessStatusCode) return string.Empty;
                    return await resp.Content.ReadAsStringAsync();
                }
            }
        }

        private static string FormatFileSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1024L * 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("F1") + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("F2") + " GB";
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

        private static string StripHtmlPreserveLines(string html)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string s = Regex.Replace(html, "<script[^>]*>[\\s\\S]*?</script>", string.Empty, RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<style[^>]*>[\\s\\S]*?</style>", string.Empty, RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<(br|/p|/div|/li|/h[1-6])[^>]*>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<[^>]+>", string.Empty);
            s = System.Net.WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, "\n{3,}", "\n\n");
            return s.Trim();
        }

        private static string TrimErr(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "Unknown error";
            string s = raw.Replace("\r", " ").Replace("\n", " ");
            return s.Length > 180 ? s.Substring(0, 180) : s;
        }

        private static string GetStr(JsonObject o, string key, string defVal)
        {
            if (o.ContainsKey(key) && o[key].ValueType == JsonValueType.String) return o[key].GetString();
            return defVal;
        }

        private static int GetInt(JsonObject o, string key, int defVal)
        {
            if (o.ContainsKey(key) && o[key].ValueType == JsonValueType.Number) return (int)o[key].GetNumber();
            return defVal;
        }

        private static long GetLong(JsonObject o, string key, long defVal)
        {
            if (o.ContainsKey(key) && o[key].ValueType == JsonValueType.Number) return (long)o[key].GetNumber();
            return defVal;
        }

        private static bool GetBool(JsonObject o, string key, bool defVal)
        {
            if (o.ContainsKey(key) && o[key].ValueType == JsonValueType.Boolean) return o[key].GetBoolean();
            return defVal;
        }
    }
}
