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
        private const string Scopes = "offline_access User.Read Mail.ReadWrite Mail.Send Contacts.Read Calendars.Read";
        private static readonly HttpClient _http = CreateClient();

        private static HttpClient CreateClient()
        {
            HttpClient c = new HttpClient();
            c.Timeout = TimeSpan.FromSeconds(30);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("MetroWorkspaceW10M/0.0.1");
            return c;
        }

        public async Task<MsDeviceCodeResult> StartDeviceCodeAsync(string clientId)
        {
            MsDeviceCodeResult res = new MsDeviceCodeResult();
            if (string.IsNullOrWhiteSpace(clientId))
            {
                res.ErrorMessage = "Enter a Microsoft Azure Client ID in Settings -> OAuth Credentials first.";
                return res;
            }
            try
            {
                List<KeyValuePair<string, string>> form = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("client_id", clientId.Trim()),
                    new KeyValuePair<string, string>("scope", Scopes)
                };

                using (HttpResponseMessage resp = await _http.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode", new FormUrlEncodedContent(form)))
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

                using (HttpResponseMessage resp = await _http.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/token", new FormUrlEncodedContent(form)))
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

                using (HttpResponseMessage resp = await _http.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/token", new FormUrlEncodedContent(form)))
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

            int cap = Math.Max(5, Math.Min(60, maxResults));
            string graphFolder = MapFolderToGraph(folder);
            string url = string.IsNullOrEmpty(graphFolder)
                ? "https://graph.microsoft.com/v1.0/me/messages?$top=" + cap + "&$orderby=receivedDateTime desc"
                : "https://graph.microsoft.com/v1.0/me/mailFolders/" + graphFolder + "/messages?$top=" + cap + "&$orderby=receivedDateTime desc";

            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                url = "https://graph.microsoft.com/v1.0/me/messages?$top=" + cap + "&$search=\"" + Uri.EscapeDataString(searchQuery.Trim()) + "\"";
            }

            string json = await GetJsonAsync(url, acc.AccessToken);
            if (string.IsNullOrEmpty(json)) return list;

            JsonObject root = JsonObject.Parse(json);
            if (!root.ContainsKey("value") || root["value"].ValueType != JsonValueType.Array) return list;

            JsonArray arr = root["value"].GetArray();
            for (int i = 0; i < arr.Count; i++)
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
                    item.DateText = (loc.Date == DateTime.Now.Date) ? loc.ToString("h:mm tt") : loc.ToString("MMM d");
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
            return list;
        }

        public async Task<string> SendMessageAsync(AccountConfig acc, string clientId, string to, string cc, string subject, string body)
        {
            if (!await EnsureValidTokenAsync(acc, clientId)) return "Outlook token expired. Re-authenticate in Accounts.";

            JsonObject root = new JsonObject();
            JsonObject msg = new JsonObject();
            msg["subject"] = JsonValue.CreateStringValue(subject ?? string.Empty);

            JsonObject bodyObj = new JsonObject();
            bodyObj["contentType"] = JsonValue.CreateStringValue("Text");
            bodyObj["content"] = JsonValue.CreateStringValue(body ?? string.Empty);
            msg["body"] = bodyObj;

            msg["toRecipients"] = BuildRecipientsArray(to);
            if (!string.IsNullOrWhiteSpace(cc)) msg["ccRecipients"] = BuildRecipientsArray(cc);

            root["message"] = msg;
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

        public async Task<List<ContactItem>> FetchContactsAsync(AccountConfig acc, string clientId)
        {
            List<ContactItem> list = new List<ContactItem>();
            if (!await EnsureValidTokenAsync(acc, clientId)) return list;

            string json = await GetJsonAsync("https://graph.microsoft.com/v1.0/me/contacts?$top=200", acc.AccessToken);
            if (string.IsNullOrEmpty(json)) return list;

            JsonObject root = JsonObject.Parse(json);
            if (!root.ContainsKey("value") || root["value"].ValueType != JsonValueType.Array) return list;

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
            return list;
        }

        public async Task<List<CalendarEventItem>> FetchCalendarEventsAsync(AccountConfig acc, string clientId, int daysAhead)
        {
            List<CalendarEventItem> list = new List<CalendarEventItem>();
            if (!await EnsureValidTokenAsync(acc, clientId)) return list;

            string startIso = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ");
            string endIso = DateTime.UtcNow.AddDays(Math.Max(7, daysAhead)).ToString("yyyy-MM-ddTHH:mm:ssZ");
            string url = "https://graph.microsoft.com/v1.0/me/calendarView?startDateTime=" + Uri.EscapeDataString(startIso)
                + "&endDateTime=" + Uri.EscapeDataString(endIso) + "&$top=100&$orderby=start/dateTime";

            string json = await GetJsonAsync(url, acc.AccessToken);
            if (string.IsNullOrEmpty(json)) return list;

            JsonObject root = JsonObject.Parse(json);
            if (!root.ContainsKey("value") || root["value"].ValueType != JsonValueType.Array) return list;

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
                        item.StartText = item.IsAllDay ? (local.ToString("ddd, MMM d") + " (All Day)") : local.ToString("ddd, MMM d  h:mm tt");
                    }
                }
                list.Add(item);
            }
            return list;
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

        private static string StripHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string s = Regex.Replace(html, "<script[^>]*>[\\s\\S]*?</script>", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<style[^>]*>[\\s\\S]*?</style>", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<[^>]+>", " ");
            s = System.Net.WebUtility.HtmlDecode(s);
            return Regex.Replace(s, "\\s+", " ").Trim();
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

        private static bool GetBool(JsonObject o, string key, bool defVal)
        {
            if (o.ContainsKey(key) && o[key].ValueType == JsonValueType.Boolean) return o[key].GetBoolean();
            return defVal;
        }
    }
}
