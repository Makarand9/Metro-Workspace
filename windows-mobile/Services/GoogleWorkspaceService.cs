using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using MetroWorkspaceW10M.Models;
using Windows.ApplicationModel.Contacts;
using Windows.Data.Json;

namespace MetroWorkspaceW10M.Services
{
    public class GoogleTokenResult
    {
        public bool Success { get; set; }
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        public int ExpiresInSeconds { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class GoogleWorkspaceService
    {
        private const string RedirectUri = "http://127.0.0.1";
        private static readonly HttpClient _http = CreateClient();
        public string LastError { get; private set; }

        private static HttpClient CreateClient()
        {
            HttpClient c = new HttpClient();
            c.Timeout = TimeSpan.FromSeconds(15);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("MetroWorkspaceW10M/0.0.12.4");
            return c;
        }

        public static string BuildAuthUrl(string clientId)
        {
            string scopes =
                "https://www.googleapis.com/auth/gmail.modify " +
                "https://www.googleapis.com/auth/contacts " +
                "https://www.googleapis.com/auth/calendar " +
                "https://www.googleapis.com/auth/tasks " +
                "https://www.googleapis.com/auth/drive " +
                "https://www.googleapis.com/auth/userinfo.email";

            return "https://accounts.google.com/o/oauth2/v2/auth"
                + "?client_id=" + Uri.EscapeDataString((clientId ?? string.Empty).Trim())
                + "&redirect_uri=" + Uri.EscapeDataString(RedirectUri)
                + "&response_type=code"
                + "&access_type=offline"
                + "&prompt=consent"
                + "&scope=" + Uri.EscapeDataString(scopes);
        }

        public static string ExtractAuthCode(string rawInput)
        {
            if (string.IsNullOrWhiteSpace(rawInput)) return string.Empty;
            string s = rawInput.Trim();
            if (s.IndexOf("accounts.google.com/o/oauth2", StringComparison.OrdinalIgnoreCase) >= 0 && s.IndexOf("code=", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return string.Empty;
            }
            int idx = s.IndexOf("?code=", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) idx += 1;
            else idx = s.IndexOf("&code=", StringComparison.OrdinalIgnoreCase) >= 0 ? s.IndexOf("&code=", StringComparison.OrdinalIgnoreCase) + 1 : s.IndexOf("code=", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string sub = s.Substring(idx + 5);
                int amp = sub.IndexOf('&');
                if (amp >= 0) sub = sub.Substring(0, amp);
                int hash = sub.IndexOf('#');
                if (hash >= 0) sub = sub.Substring(0, hash);
                int ws = sub.IndexOfAny(new[] { ' ', '\r', '\n', '\t' });
                if (ws >= 0) sub = sub.Substring(0, ws);
                return Uri.UnescapeDataString(sub.Trim());
            }
            return s;
        }

        public async Task<GoogleTokenResult> ExchangeAuthCodeAsync(string clientId, string clientSecret, string codeOrUrl)
        {
            GoogleTokenResult res = new GoogleTokenResult();
            string code = ExtractAuthCode(codeOrUrl);
            if (string.IsNullOrWhiteSpace(code))
            {
                res.ErrorMessage = "Authorization code is empty.";
                return res;
            }
            if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            {
                res.ErrorMessage = "Enter Google Client ID and Client Secret in Settings -> OAuth Credentials first.";
                return res;
            }

            try
            {
                List<KeyValuePair<string, string>> form = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("code", code),
                    new KeyValuePair<string, string>("client_id", clientId.Trim()),
                    new KeyValuePair<string, string>("client_secret", clientSecret.Trim()),
                    new KeyValuePair<string, string>("redirect_uri", RedirectUri),
                    new KeyValuePair<string, string>("grant_type", "authorization_code")
                };

                using (HttpResponseMessage resp = await _http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form)))
                {
                    string body = await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode)
                    {
                        res.ErrorMessage = "Token exchange failed (" + (int)resp.StatusCode + "): " + TrimErr(body);
                        return res;
                    }
                    JsonObject jo = JsonObject.Parse(body);
                    res.AccessToken = GetStr(jo, "access_token", string.Empty);
                    res.RefreshToken = GetStr(jo, "refresh_token", string.Empty);
                    res.ExpiresInSeconds = GetInt(jo, "expires_in", 3600);
                    res.Success = !string.IsNullOrEmpty(res.AccessToken);
                    if (!res.Success) res.ErrorMessage = "Google returned no access token.";
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = "OAuth exchange error: " + ex.Message;
                return res;
            }
        }

        public async Task<bool> EnsureValidTokenAsync(AccountConfig acc, string clientId, string clientSecret)
        {
            LastError = string.Empty;
            if (acc == null) { LastError = "Account is null."; return false; }
            if (!string.IsNullOrEmpty(acc.AccessToken) && acc.TokenExpiryUtcTicks > DateTime.UtcNow.AddMinutes(2).Ticks)
            {
                return true;
            }
            if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            {
                LastError = "Google Client ID or Client Secret is missing in Settings -> OAuth Credentials.";
                return false;
            }
            if (string.IsNullOrEmpty(acc.RefreshToken))
            {
                LastError = "No refresh token saved — tap RE-AUTH in Settings (or + account) to sign in again.";
                return false;
            }

            try
            {
                List<KeyValuePair<string, string>> form = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("refresh_token", acc.RefreshToken.Trim()),
                    new KeyValuePair<string, string>("client_id", clientId.Trim()),
                    new KeyValuePair<string, string>("client_secret", clientSecret.Trim()),
                    new KeyValuePair<string, string>("grant_type", "refresh_token")
                };

                using (HttpResponseMessage resp = await _http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form)))
                {
                    string body = await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode)
                    {
                        string hint = string.Empty;
                        if (body.IndexOf("invalid_grant", StringComparison.OrdinalIgnoreCase) >= 0)
                            hint = " (Refresh token expired/revoked — tap RE-AUTH in Settings to sign in again; publish Google Cloud app to Production to avoid 7-day expiry.)";
                        else if (body.IndexOf("invalid_client", StringComparison.OrdinalIgnoreCase) >= 0 || body.IndexOf("unauthorized_client", StringComparison.OrdinalIgnoreCase) >= 0)
                            hint = " (Client ID / Client Secret mismatch — re-check Settings -> OAuth Credentials and tap RE-AUTH.)";
                        LastError = "HTTP " + (int)resp.StatusCode + ": " + TrimErr(body) + hint;
                        return false;
                    }
                    JsonObject jo = JsonObject.Parse(body);
                    string tok = GetStr(jo, "access_token", string.Empty);
                    string newRef = GetStr(jo, "refresh_token", string.Empty);
                    int exp = GetInt(jo, "expires_in", 3600);
                    if (!string.IsNullOrEmpty(tok))
                    {
                        acc.AccessToken = tok;
                        if (!string.IsNullOrEmpty(newRef)) acc.RefreshToken = newRef;
                        acc.TokenExpiryUtcTicks = DateTime.UtcNow.AddSeconds(exp).Ticks;
                        return true;
                    }
                    LastError = "Google returned an empty access token.";
                }
            }
            catch (Exception ex)
            {
                LastError = ex.InnerException != null ? (ex.Message + " -> " + ex.InnerException.Message) : ex.Message;
            }
            return false;
        }

        public async Task<string> FetchUserEmailAsync(string accessToken)
        {
            try
            {
                string json = await GetJsonAsync("https://gmail.googleapis.com/gmail/v1/users/me/profile", accessToken);
                if (!string.IsNullOrEmpty(json))
                {
                    JsonObject jo = JsonObject.Parse(json);
                    string email = GetStr(jo, "emailAddress", string.Empty);
                    if (!string.IsNullOrEmpty(email)) return email;
                }
            }
            catch { }
            return string.Empty;
        }

        public async Task<List<MailMessageItem>> FetchMessagesAsync(AccountConfig acc, string clientId, string clientSecret, string folder, string searchQuery, int maxResults)
        {
            List<MailMessageItem> list = new List<MailMessageItem>();
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return list;

            int targetCount = (maxResults <= 0) ? 50 : Math.Min(200, Math.Max(1, maxResults));
            string label = MapFolderToGmailLabel(folder);

            List<string> msgIds = new List<string>();
            string pageToken = string.Empty;

            while (msgIds.Count < targetCount)
            {
                if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) break;

                int pageSize = Math.Min(100, targetCount - msgIds.Count);
                StringBuilder url = new StringBuilder("https://gmail.googleapis.com/gmail/v1/users/me/messages?maxResults=" + pageSize);
                if (!string.IsNullOrEmpty(label))
                {
                    url.Append("&labelIds=").Append(Uri.EscapeDataString(label));
                }
                if (!string.IsNullOrWhiteSpace(searchQuery))
                {
                    url.Append("&q=").Append(Uri.EscapeDataString(searchQuery.Trim()));
                }
                if (!string.IsNullOrEmpty(pageToken))
                {
                    url.Append("&pageToken=").Append(Uri.EscapeDataString(pageToken));
                }

                string listJson = await GetJsonAsync(url.ToString(), acc.AccessToken);
                if (string.IsNullOrEmpty(listJson)) break;

                JsonObject root = JsonObject.Parse(listJson);
                if (root.ContainsKey("messages") && root["messages"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["messages"].GetArray();
                    for (int i = 0; i < arr.Count && msgIds.Count < targetCount; i++)
                    {
                        JsonObject stub = arr[i].GetObject();
                        string msgId = GetStr(stub, "id", string.Empty);
                        if (!string.IsNullOrEmpty(msgId)) msgIds.Add(msgId);
                    }
                }

                pageToken = GetStr(root, "nextPageToken", string.Empty);
                if (string.IsNullOrEmpty(pageToken)) break;
            }

            const int batchSize = 6;
            for (int i = 0; i < msgIds.Count; i += batchSize)
            {
                if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) break;
                int count = Math.Min(batchSize, msgIds.Count - i);
                List<Task<MailMessageItem>> batch = new List<Task<MailMessageItem>>(count);
                for (int j = 0; j < count; j++)
                {
                    string id = msgIds[i + j];
                    batch.Add(Task.Run(async () =>
                    {
                        try
                        {
                            string detailUrl = "https://gmail.googleapis.com/gmail/v1/users/me/messages/" + Uri.EscapeDataString(id) + "?format=full";
                            string detailJson = await GetJsonAsync(detailUrl, acc.AccessToken);
                            if (string.IsNullOrEmpty(detailJson)) return null;
                            return ParseGmailMessage(detailJson, acc, folder);
                        }
                        catch { return null; }
                    }));
                }
                MailMessageItem[] results = await Task.WhenAll(batch);
                for (int r = 0; r < results.Length; r++)
                {
                    if (results[r] != null) list.Add(results[r]);
                }
            }
            return list;
        }

        private static string BuildMimeRawBase64Url(string from, string to, string cc, string bcc, string subject, string body, List<EmailAttachmentItem> attachments)
        {
            StringBuilder mime = new StringBuilder();
            mime.Append("From: ").Append(from).Append("\r\n");
            if (!string.IsNullOrWhiteSpace(to)) mime.Append("To: ").Append(to).Append("\r\n");
            if (!string.IsNullOrWhiteSpace(cc)) mime.Append("Cc: ").Append(cc).Append("\r\n");
            if (!string.IsNullOrWhiteSpace(bcc)) mime.Append("Bcc: ").Append(bcc).Append("\r\n");
            mime.Append("Subject: ").Append(subject ?? string.Empty).Append("\r\n");
            mime.Append("MIME-Version: 1.0\r\n");

            if (attachments == null || attachments.Count == 0)
            {
                mime.Append("Content-Type: text/plain; charset=\"UTF-8\"\r\n");
                mime.Append("\r\n");
                mime.Append(body ?? string.Empty);
            }
            else
            {
                string boundary = "mw_bound_" + Guid.NewGuid().ToString("N");
                mime.Append("Content-Type: multipart/mixed; boundary=\"").Append(boundary).Append("\"\r\n");
                mime.Append("\r\n");

                mime.Append("--").Append(boundary).Append("\r\n");
                mime.Append("Content-Type: text/plain; charset=\"UTF-8\"\r\n");
                mime.Append("Content-Transfer-Encoding: 8bit\r\n");
                mime.Append("\r\n");
                mime.Append(body ?? string.Empty).Append("\r\n");

                for (int i = 0; i < attachments.Count; i++)
                {
                    EmailAttachmentItem att = attachments[i];
                    if (att == null || att.InlineData == null || att.InlineData.Length == 0) continue;
                    string safeFile = (att.FileName ?? "attachment.bin").Replace("\"", string.Empty);
                    string ct = string.IsNullOrWhiteSpace(att.MimeType) ? "application/octet-stream" : att.MimeType;

                    mime.Append("--").Append(boundary).Append("\r\n");
                    mime.Append("Content-Type: ").Append(ct).Append("; name=\"").Append(safeFile).Append("\"\r\n");
                    mime.Append("Content-Disposition: attachment; filename=\"").Append(safeFile).Append("\"\r\n");
                    mime.Append("Content-Transfer-Encoding: base64\r\n");
                    mime.Append("\r\n");

                    string b64 = Convert.ToBase64String(att.InlineData);
                    for (int pos = 0; pos < b64.Length; pos += 76)
                    {
                        int len = Math.Min(76, b64.Length - pos);
                        mime.Append(b64.Substring(pos, len)).Append("\r\n");
                    }
                }
                mime.Append("--").Append(boundary).Append("--\r\n");
            }

            return Convert.ToBase64String(Encoding.UTF8.GetBytes(mime.ToString()))
                .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        public async Task<string> SendMessageAsync(AccountConfig acc, string clientId, string clientSecret, string to, string cc, string bcc, string subject, string body, List<EmailAttachmentItem> attachments)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return "Google token expired. Re-authenticate in Accounts.";

            string rawBase64Url = BuildMimeRawBase64Url(acc.Email, to, cc, bcc, subject, body, attachments);
            JsonObject payload = new JsonObject();
            payload["raw"] = JsonValue.CreateStringValue(rawBase64Url);

            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://gmail.googleapis.com/gmail/v1/users/me/messages/send"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    if (resp.IsSuccessStatusCode) return string.Empty;
                    string err = await resp.Content.ReadAsStringAsync();
                    return "Gmail send failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                }
            }
        }

        public async Task<string> SaveDraftAsync(AccountConfig acc, string clientId, string clientSecret, string to, string cc, string bcc, string subject, string body, List<EmailAttachmentItem> attachments)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return "Google token expired. Re-authenticate in Accounts.";

            string rawBase64Url = BuildMimeRawBase64Url(acc.Email, to, cc, bcc, subject, body, attachments);
            JsonObject msgObj = new JsonObject();
            msgObj["raw"] = JsonValue.CreateStringValue(rawBase64Url);
            JsonObject payload = new JsonObject();
            payload["message"] = msgObj;

            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://gmail.googleapis.com/gmail/v1/users/me/drafts"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    if (resp.IsSuccessStatusCode) return string.Empty;
                    string err = await resp.Content.ReadAsStringAsync();
                    return "Gmail draft failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                }
            }
        }

        public async Task<bool> ArchiveMessageAsync(AccountConfig acc, string clientId, string clientSecret, string msgId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return false;
            JsonArray removeLabels = new JsonArray();
            removeLabels.Add(JsonValue.CreateStringValue("INBOX"));
            JsonObject payload = new JsonObject();
            payload["removeLabelIds"] = removeLabels;

            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://gmail.googleapis.com/gmail/v1/users/me/messages/" + Uri.EscapeDataString(msgId) + "/modify"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<byte[]> DownloadAttachmentAsync(AccountConfig acc, string clientId, string clientSecret, string msgId, string attachmentId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return null;
            try
            {
                string url = "https://gmail.googleapis.com/gmail/v1/users/me/messages/" + Uri.EscapeDataString(msgId)
                    + "/attachments/" + Uri.EscapeDataString(attachmentId);
                string json = await GetJsonAsync(url, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) return null;
                JsonObject jo = JsonObject.Parse(json);
                string data = GetStr(jo, "data", string.Empty);
                if (string.IsNullOrEmpty(data)) return null;
                string s = data.Replace('-', '+').Replace('_', '/');
                int mod = s.Length % 4;
                if (mod == 2) s += "==";
                else if (mod == 3) s += "=";
                return Convert.FromBase64String(s);
            }
            catch
            {
                return null;
            }
        }

        public async Task<bool> ModifyMessageFlagsAsync(AccountConfig acc, string clientId, string clientSecret, string msgId, bool? markRead, bool? isStarred)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return false;
            JsonArray addLabels = new JsonArray();
            JsonArray removeLabels = new JsonArray();

            if (markRead.HasValue)
            {
                if (markRead.Value) removeLabels.Add(JsonValue.CreateStringValue("UNREAD"));
                else addLabels.Add(JsonValue.CreateStringValue("UNREAD"));
            }
            if (isStarred.HasValue)
            {
                if (isStarred.Value) addLabels.Add(JsonValue.CreateStringValue("STARRED"));
                else removeLabels.Add(JsonValue.CreateStringValue("STARRED"));
            }

            JsonObject payload = new JsonObject();
            payload["addLabelIds"] = addLabels;
            payload["removeLabelIds"] = removeLabels;

            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://gmail.googleapis.com/gmail/v1/users/me/messages/" + Uri.EscapeDataString(msgId) + "/modify"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<bool> TrashMessageAsync(AccountConfig acc, string clientId, string clientSecret, string msgId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return false;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://gmail.googleapis.com/gmail/v1/users/me/messages/" + Uri.EscapeDataString(msgId) + "/trash"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<List<ContactItem>> FetchContactsAsync(AccountConfig acc, string clientId, string clientSecret)
        {
            List<ContactItem> list = new List<ContactItem>();
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return list;

            string pageToken = string.Empty;
            while (list.Count < 600)
            {
                if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) break;

                string url = "https://people.googleapis.com/v1/people/me/connections?pageSize=500&personFields=names,emailAddresses,phoneNumbers,organizations";
                if (!string.IsNullOrEmpty(pageToken))
                {
                    url += "&pageToken=" + Uri.EscapeDataString(pageToken);
                }

                string json = await GetJsonAsync(url, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) break;

                JsonObject root = JsonObject.Parse(json);
                if (root.ContainsKey("connections") && root["connections"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["connections"].GetArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        JsonObject p = arr[i].GetObject();
                        ContactItem c = new ContactItem
                        {
                            Id = GetStr(p, "resourceName", Guid.NewGuid().ToString("N")),
                            AccountId = acc.Id,
                            Source = "Google (" + acc.Email + ")"
                        };

                        if (p.ContainsKey("names") && p["names"].ValueType == JsonValueType.Array)
                        {
                            JsonArray names = p["names"].GetArray();
                            if (names.Count > 0) c.DisplayName = GetStr(names[0].GetObject(), "displayName", string.Empty);
                        }
                        if (p.ContainsKey("emailAddresses") && p["emailAddresses"].ValueType == JsonValueType.Array)
                        {
                            JsonArray emails = p["emailAddresses"].GetArray();
                            if (emails.Count > 0) c.Email = GetStr(emails[0].GetObject(), "value", string.Empty);
                        }
                        if (p.ContainsKey("phoneNumbers") && p["phoneNumbers"].ValueType == JsonValueType.Array)
                        {
                            JsonArray phones = p["phoneNumbers"].GetArray();
                            if (phones.Count > 0) c.Phone = GetStr(phones[0].GetObject(), "value", string.Empty);
                        }
                        if (p.ContainsKey("organizations") && p["organizations"].ValueType == JsonValueType.Array)
                        {
                            JsonArray orgs = p["organizations"].GetArray();
                            if (orgs.Count > 0) c.Organization = GetStr(orgs[0].GetObject(), "name", string.Empty);
                        }

                        if (string.IsNullOrWhiteSpace(c.DisplayName))
                        {
                            c.DisplayName = !string.IsNullOrWhiteSpace(c.Email) ? c.Email : c.Phone;
                        }
                        if (!string.IsNullOrWhiteSpace(c.DisplayName)) list.Add(c);
                    }
                }

                pageToken = GetStr(root, "nextPageToken", string.Empty);
                if (string.IsNullOrEmpty(pageToken)) break;
            }
            return list;
        }

        public async Task<string> CreateContactAsync(AccountConfig acc, string clientId, string clientSecret, string name, string email, string phone, string company)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return "Google token expired.";
            try
            {
                JsonObject payload = new JsonObject();
                JsonArray names = new JsonArray();
                JsonObject nObj = new JsonObject();
                nObj["givenName"] = JsonValue.CreateStringValue(name ?? string.Empty);
                names.Add(nObj);
                payload["names"] = names;

                if (!string.IsNullOrWhiteSpace(email))
                {
                    JsonArray emails = new JsonArray();
                    JsonObject eObj = new JsonObject();
                    eObj["value"] = JsonValue.CreateStringValue(email.Trim());
                    emails.Add(eObj);
                    payload["emailAddresses"] = emails;
                }
                if (!string.IsNullOrWhiteSpace(phone))
                {
                    JsonArray phones = new JsonArray();
                    JsonObject pObj = new JsonObject();
                    pObj["value"] = JsonValue.CreateStringValue(phone.Trim());
                    phones.Add(pObj);
                    payload["phoneNumbers"] = phones;
                }
                if (!string.IsNullOrWhiteSpace(company))
                {
                    JsonArray orgs = new JsonArray();
                    JsonObject oObj = new JsonObject();
                    oObj["name"] = JsonValue.CreateStringValue(company.Trim());
                    orgs.Add(oObj);
                    payload["organizations"] = orgs;
                }

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://people.googleapis.com/v1/people:createContact"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                    req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await _http.SendAsync(req))
                    {
                        if (resp.IsSuccessStatusCode) return string.Empty;
                        string err = await resp.Content.ReadAsStringAsync();
                        return "Create contact failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                    }
                }
            }
            catch (Exception ex)
            {
                return "Create contact error: " + ex.Message;
            }
        }

        public async Task<bool> DeleteContactAsync(AccountConfig acc, string clientId, string clientSecret, string resourceName)
        {
            if (string.IsNullOrWhiteSpace(resourceName)) return false;
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return false;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, "https://people.googleapis.com/v1/" + resourceName + ":deleteContact"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<int> ExportContactsToLumiaAsync(List<ContactItem> contacts)
        {
            int exported = 0;
            if (contacts == null || contacts.Count == 0) return 0;
            try
            {
                ContactStore store = await ContactManager.RequestStoreAsync(ContactStoreAccessType.AppContactsReadWrite);
                if (store == null) return 0;

                IReadOnlyList<ContactList> lists = await store.FindContactListsAsync();
                ContactList targetList = null;
                for (int i = 0; i < lists.Count; i++)
                {
                    if (string.Equals(lists[i].DisplayName, "Metro Workspace", StringComparison.OrdinalIgnoreCase))
                    {
                        targetList = lists[i];
                        break;
                    }
                }
                if (targetList == null)
                {
                    targetList = await store.CreateContactListAsync("Metro Workspace");
                }

                for (int i = 0; i < contacts.Count; i++)
                {
                    ContactItem item = contacts[i];
                    if (string.IsNullOrWhiteSpace(item.DisplayName)) continue;
                    Contact native = new Contact();
                    native.FirstName = item.DisplayName;
                    if (!string.IsNullOrWhiteSpace(item.Email))
                    {
                        native.Emails.Add(new ContactEmail { Address = item.Email, Kind = ContactEmailKind.Personal });
                    }
                    if (!string.IsNullOrWhiteSpace(item.Phone))
                    {
                        native.Phones.Add(new ContactPhone { Number = item.Phone, Kind = ContactPhoneKind.Mobile });
                    }
                    await targetList.SaveContactAsync(native);
                    exported++;
                }
            }
            catch { }
            return exported;
        }

        public async Task<List<CalendarEventItem>> FetchCalendarEventsAsync(AccountConfig acc, string clientId, string clientSecret, int daysAhead)
        {
            List<CalendarEventItem> list = new List<CalendarEventItem>();
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return list;

            int safeDays = (daysAhead <= 0) ? 365 : Math.Min(365, daysAhead);
            string timeMin = (daysAhead <= 0)
                ? DateTime.UtcNow.AddMonths(-6).ToString("yyyy-MM-ddTHH:mm:ssZ")
                : DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ");
            string timeMax = DateTime.UtcNow.AddDays(safeDays).ToString("yyyy-MM-ddTHH:mm:ssZ");

            List<KeyValuePair<string, string>> calList = new List<KeyValuePair<string, string>>();
            string clJson = await GetJsonAsync("https://www.googleapis.com/calendar/v3/users/me/calendarList?maxResults=50", acc.AccessToken);
            if (!string.IsNullOrEmpty(clJson))
            {
                JsonObject clRoot = JsonObject.Parse(clJson);
                if (clRoot.ContainsKey("items") && clRoot["items"].ValueType == JsonValueType.Array)
                {
                    JsonArray clArr = clRoot["items"].GetArray();
                    for (int ci = 0; ci < clArr.Count; ci++)
                    {
                        JsonObject co = clArr[ci].GetObject();
                        string cid = GetStr(co, "id", string.Empty);
                        string ccol = GetStr(co, "backgroundColor", acc.ColorHex);
                        if (!string.IsNullOrEmpty(cid)) calList.Add(new KeyValuePair<string, string>(cid, string.IsNullOrEmpty(ccol) ? acc.ColorHex : ccol));
                    }
                }
            }
            if (calList.Count == 0) calList.Add(new KeyValuePair<string, string>("primary", acc.ColorHex));

            int currentYear = DateTime.Now.Year;
            for (int ci = 0; ci < calList.Count; ci++)
            {
            string calId = calList[ci].Key;
            string calColor = calList[ci].Value;
            string baseUrl = "https://www.googleapis.com/calendar/v3/calendars/" + Uri.EscapeDataString(calId) + "/events?singleEvents=true&orderBy=startTime&maxResults=250"
                + "&timeMin=" + Uri.EscapeDataString(timeMin)
                + "&timeMax=" + Uri.EscapeDataString(timeMax);

            string pageToken = string.Empty;
            int calAdded = 0;

            while (calAdded < 150 && list.Count < 500)
            {
                if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) break;

                string url = string.IsNullOrEmpty(pageToken)
                    ? baseUrl
                    : baseUrl + "&pageToken=" + Uri.EscapeDataString(pageToken);

                string json = await GetJsonAsync(url, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) break;

                JsonObject root = JsonObject.Parse(json);
                if (root.ContainsKey("items") && root["items"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["items"].GetArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        JsonObject ev = arr[i].GetObject();
                        CalendarEventItem item = new CalendarEventItem
                        {
                            Id = GetStr(ev, "id", Guid.NewGuid().ToString("N")),
                            AccountId = acc.Id,
                            Title = GetStr(ev, "summary", "(Untitled Event)"),
                            Location = GetStr(ev, "location", string.Empty),
                            Description = GetStr(ev, "description", string.Empty),
                            Source = "Google",
                            ColorHex = calColor
                        };

                        if (ev.ContainsKey("start") && ev["start"].ValueType == JsonValueType.Object)
                        {
                            JsonObject st = ev["start"].GetObject();
                            string dt = GetStr(st, "dateTime", string.Empty);
                            string dOnly = GetStr(st, "date", string.Empty);
                            if (!string.IsNullOrEmpty(dt))
                            {
                                DateTimeOffset dto;
                                if (DateTimeOffset.TryParse(dt, out dto))
                                {
                                    DateTimeOffset local = dto.ToLocalTime();
                                    item.StartUtcTicks = dto.UtcTicks;
                                    item.StartText = (local.Year == currentYear)
                                        ? local.ToString("ddd, MMM d  h:mm tt")
                                        : local.ToString("ddd, MMM d, yyyy  h:mm tt");
                                }
                                else item.StartText = dt;
                            }
                            else if (!string.IsNullOrEmpty(dOnly))
                            {
                                item.IsAllDay = true;
                                DateTime d;
                                if (DateTime.TryParse(dOnly, out d))
                                {
                                    item.StartUtcTicks = d.ToUniversalTime().Ticks;
                                    item.StartText = ((d.Year == currentYear) ? d.ToString("ddd, MMM d") : d.ToString("ddd, MMM d, yyyy")) + " (All Day)";
                                }
                                else item.StartText = dOnly;
                            }
                        }

                        if (ev.ContainsKey("end") && ev["end"].ValueType == JsonValueType.Object)
                        {
                            JsonObject en = ev["end"].GetObject();
                            string dt = GetStr(en, "dateTime", string.Empty);
                            if (!string.IsNullOrEmpty(dt))
                            {
                                DateTimeOffset dto;
                                if (DateTimeOffset.TryParse(dt, out dto)) item.EndText = dto.ToLocalTime().ToString("h:mm tt");
                            }
                        }

                        list.Add(item);
                        calAdded++;
                    }
                }

                pageToken = GetStr(root, "nextPageToken", string.Empty);
                if (string.IsNullOrEmpty(pageToken)) break;
            }
            }
            return list;
        }

        public async Task<bool> DeleteCalendarEventAsync(AccountConfig acc, string clientId, string clientSecret, string eventId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return false;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, "https://www.googleapis.com/calendar/v3/calendars/primary/events/" + Uri.EscapeDataString(eventId)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<string> CreateCalendarEventAsync(AccountConfig acc, string clientId, string clientSecret, string title, DateTime startLocal, int durationMinutes, string location, bool allDay)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return "Google token expired.";

            JsonObject payload = new JsonObject();
            payload["summary"] = JsonValue.CreateStringValue(title);
            if (!string.IsNullOrWhiteSpace(location)) payload["location"] = JsonValue.CreateStringValue(location);

            JsonObject sObj = new JsonObject();
            JsonObject eObj = new JsonObject();
            if (allDay)
            {
                sObj["date"] = JsonValue.CreateStringValue(startLocal.ToString("yyyy-MM-dd"));
                eObj["date"] = JsonValue.CreateStringValue(startLocal.AddDays(1).ToString("yyyy-MM-dd"));
            }
            else
            {
                DateTimeOffset st = new DateTimeOffset(startLocal);
                DateTimeOffset en = st.AddMinutes(Math.Max(15, durationMinutes));
                sObj["dateTime"] = JsonValue.CreateStringValue(st.ToString("o"));
                eObj["dateTime"] = JsonValue.CreateStringValue(en.ToString("o"));
            }
            payload["start"] = sObj;
            payload["end"] = eObj;

            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/calendar/v3/calendars/primary/events"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    if (resp.IsSuccessStatusCode) return string.Empty;
                    string err = await resp.Content.ReadAsStringAsync();
                    return "Calendar add failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                }
            }
        }

        public async Task<List<TaskItem>> FetchTasksAsync(AccountConfig acc, string clientId, string clientSecret)
        {
            List<TaskItem> list = new List<TaskItem>();
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return list;

            List<string> taskListIds = new List<string>();
            string listPageToken = string.Empty;
            while (true)
            {
                string listsUrl = "https://tasks.googleapis.com/tasks/v1/users/@me/lists?maxResults=100";
                if (!string.IsNullOrEmpty(listPageToken))
                {
                    listsUrl += "&pageToken=" + Uri.EscapeDataString(listPageToken);
                }
                string listsJson = await GetJsonAsync(listsUrl, acc.AccessToken);
                if (string.IsNullOrEmpty(listsJson)) break;

                JsonObject listsRoot = JsonObject.Parse(listsJson);
                if (listsRoot.ContainsKey("items") && listsRoot["items"].ValueType == JsonValueType.Array)
                {
                    JsonArray lArr = listsRoot["items"].GetArray();
                    for (int i = 0; i < lArr.Count; i++)
                    {
                        string lid = GetStr(lArr[i].GetObject(), "id", string.Empty);
                        if (!string.IsNullOrEmpty(lid)) taskListIds.Add(lid);
                    }
                }
                listPageToken = GetStr(listsRoot, "nextPageToken", string.Empty);
                if (string.IsNullOrEmpty(listPageToken)) break;
            }

            if (taskListIds.Count == 0) taskListIds.Add("@default");

            for (int li = 0; li < taskListIds.Count; li++)
            {
                string listId = taskListIds[li];
                string pageToken = string.Empty;
                while (true)
                {
                    if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) break;

                    string url = "https://tasks.googleapis.com/tasks/v1/lists/" + Uri.EscapeDataString(listId)
                        + "/tasks?showCompleted=true&showHidden=true&maxResults=100";
                    if (!string.IsNullOrEmpty(pageToken))
                    {
                        url += "&pageToken=" + Uri.EscapeDataString(pageToken);
                    }

                    string json = await GetJsonAsync(url, acc.AccessToken);
                    if (string.IsNullOrEmpty(json)) break;

                    JsonObject root = JsonObject.Parse(json);
                    if (root.ContainsKey("items") && root["items"].ValueType == JsonValueType.Array)
                    {
                        JsonArray arr = root["items"].GetArray();
                        for (int i = 0; i < arr.Count; i++)
                        {
                            JsonObject t = arr[i].GetObject();
                            string title = GetStr(t, "title", string.Empty);
                            if (string.IsNullOrWhiteSpace(title)) continue;
                            string status = GetStr(t, "status", "needsAction");
                            string due = GetStr(t, "due", string.Empty);
                            string dueText = string.Empty;
                            if (!string.IsNullOrEmpty(due))
                            {
                                DateTimeOffset dto;
                                if (DateTimeOffset.TryParse(due, out dto)) dueText = dto.ToLocalTime().ToString("MMM d");
                            }
                            list.Add(new TaskItem
                            {
                                Id = GetStr(t, "id", Guid.NewGuid().ToString("N")),
                                AccountId = acc.Id,
                                ListId = listId,
                                Title = title,
                                Notes = GetStr(t, "notes", string.Empty),
                                DueText = dueText,
                                IsCompleted = string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase),
                                Source = "Google"
                            });
                        }
                    }

                    pageToken = GetStr(root, "nextPageToken", string.Empty);
                    if (string.IsNullOrEmpty(pageToken)) break;
                }
            }
            return list;
        }

        public async Task<string> AddTaskAsync(AccountConfig acc, string clientId, string clientSecret, string title, string notes, string dueDateYyyyMmDd)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return "Google token expired.";
            JsonObject payload = new JsonObject();
            payload["title"] = JsonValue.CreateStringValue(title);
            if (!string.IsNullOrWhiteSpace(notes)) payload["notes"] = JsonValue.CreateStringValue(notes);
            DateTime dueDt;
            if (!string.IsNullOrWhiteSpace(dueDateYyyyMmDd) && DateTime.TryParse(dueDateYyyyMmDd.Trim(), out dueDt))
            {
                payload["due"] = JsonValue.CreateStringValue(dueDt.ToString("yyyy-MM-dd") + "T00:00:00.000Z");
            }

            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://tasks.googleapis.com/tasks/v1/lists/@default/tasks"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    if (resp.IsSuccessStatusCode) return string.Empty;
                    string err = await resp.Content.ReadAsStringAsync();
                    return "Task add failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                }
            }
        }

        public async Task<bool> DeleteTaskAsync(AccountConfig acc, string clientId, string clientSecret, TaskItem task)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return false;
            string listId = string.IsNullOrEmpty(task.ListId) ? "@default" : task.ListId;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, "https://tasks.googleapis.com/tasks/v1/lists/" + Uri.EscapeDataString(listId) + "/tasks/" + Uri.EscapeDataString(task.Id)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        public async Task<bool> ToggleTaskCompleteAsync(AccountConfig acc, string clientId, string clientSecret, TaskItem task)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return false;
            JsonObject payload = new JsonObject();
            payload["id"] = JsonValue.CreateStringValue(task.Id);
            payload["title"] = JsonValue.CreateStringValue(task.Title);
            payload["status"] = JsonValue.CreateStringValue(task.IsCompleted ? "completed" : "needsAction");

            string listId = string.IsNullOrEmpty(task.ListId) ? "@default" : task.ListId;
            using (HttpRequestMessage req = new HttpRequestMessage(new HttpMethod("PATCH"), "https://tasks.googleapis.com/tasks/v1/lists/" + Uri.EscapeDataString(listId) + "/tasks/" + Uri.EscapeDataString(task.Id)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        // ==================== GOOGLE DRIVE & DOCS (drive scope) ====================
        public async Task<List<OneDriveItem>> FetchDriveItemsAsync(AccountConfig acc, string clientId, string clientSecret, string folderId, string searchQuery, string filterMode = "ALL")
        {
            List<OneDriveItem> list = new List<OneDriveItem>();
            LastError = string.Empty;
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret))
            {
                LastError = "Google token expired. Remove & re-add your Google account in Settings.";
                return list;
            }

            string q;
            string orderBy = "folder,modifiedTime desc";
            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                string safeQ = searchQuery.Trim().Replace("'", "\\'");
                q = "trashed=false and name contains '" + safeQ + "'";
            }
            else if (!string.IsNullOrWhiteSpace(folderId))
            {
                q = "'" + folderId.Replace("'", string.Empty) + "' in parents and trashed=false";
                orderBy = "folder,name";
            }
            else if (filterMode == "ROOT")
            {
                q = "'root' in parents and trashed=false";
                orderBy = "folder,name";
            }
            else if (filterMode == "DOCS")
            {
                q = "mimeType='application/vnd.google-apps.document' and trashed=false";
                orderBy = "modifiedTime desc";
            }
            else if (filterMode == "SHEETS")
            {
                q = "mimeType='application/vnd.google-apps.spreadsheet' and trashed=false";
                orderBy = "modifiedTime desc";
            }
            else if (filterMode == "SLIDES")
            {
                q = "mimeType='application/vnd.google-apps.presentation' and trashed=false";
                orderBy = "modifiedTime desc";
            }
            else if (filterMode == "SHARED")
            {
                q = "sharedWithMe=true and trashed=false";
                orderBy = "modifiedTime desc";
            }
            else
            {
                q = "trashed=false";
                orderBy = "modifiedTime desc";
            }

            string pageToken = string.Empty;
            while (list.Count < 150)
            {
                if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) break;

                string url = "https://www.googleapis.com/drive/v3/files?pageSize=150&supportsAllDrives=true&includeItemsFromAllDrives=true"
                    + "&orderBy=" + Uri.EscapeDataString(orderBy)
                    + "&fields=" + Uri.EscapeDataString("nextPageToken,files(id,name,mimeType,size,modifiedTime,webViewLink)")
                    + "&q=" + Uri.EscapeDataString(q);
                if (!string.IsNullOrEmpty(pageToken)) url += "&pageToken=" + Uri.EscapeDataString(pageToken);

                string json = await GetJsonAsync(url, acc.AccessToken);
                if (string.IsNullOrEmpty(json)) break;

                JsonObject root = JsonObject.Parse(json);
                if (root.ContainsKey("files") && root["files"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["files"].GetArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        JsonObject f = arr[i].GetObject();
                        string mime = GetStr(f, "mimeType", string.Empty);
                        bool isFolder = string.Equals(mime, "application/vnd.google-apps.folder", StringComparison.OrdinalIgnoreCase);
                        long size = 0;
                        string szStr = GetStr(f, "size", string.Empty);
                        if (!string.IsNullOrEmpty(szStr)) long.TryParse(szStr, out size);

                        string modRaw = GetStr(f, "modifiedTime", string.Empty);
                        string modText = string.Empty;
                        DateTimeOffset dto;
                        if (DateTimeOffset.TryParse(modRaw, out dto)) modText = dto.ToLocalTime().ToString("MMM d, yyyy");

                        string sizeLabel;
                        if (isFolder) sizeLabel = "FOLDER";
                        else if (mime == "application/vnd.google-apps.document") sizeLabel = "GOOGLE DOC";
                        else if (mime == "application/vnd.google-apps.spreadsheet") sizeLabel = "GOOGLE SHEET";
                        else if (mime == "application/vnd.google-apps.presentation") sizeLabel = "GOOGLE SLIDES";
                        else sizeLabel = FormatDriveSize(size);

                        list.Add(new OneDriveItem
                        {
                            Id = GetStr(f, "id", string.Empty),
                            AccountId = acc.Id,
                            Name = GetStr(f, "name", "(Unnamed)"),
                            IsFolder = isFolder,
                            SizeBytes = size,
                            SizeText = sizeLabel,
                            ModifiedText = modText,
                            ParentId = folderId ?? string.Empty,
                            WebUrl = GetStr(f, "webViewLink", string.Empty),
                            Provider = "GoogleDrive",
                            MimeType = mime
                        });
                    }
                }

                pageToken = GetStr(root, "nextPageToken", string.Empty);
                if (string.IsNullOrEmpty(pageToken)) break;
            }

            if (filterMode == "ROOT" || !string.IsNullOrWhiteSpace(folderId))
            {
                list.Sort(delegate (OneDriveItem a, OneDriveItem b)
                {
                    if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
                    return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
            }
            return list;
        }

        public async Task<string> CreateDriveFolderAsync(AccountConfig acc, string clientId, string clientSecret, string parentFolderId, string folderName)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return "Google token expired.";
            if (string.IsNullOrWhiteSpace(folderName)) return "Enter a folder name.";

            try
            {
                JsonObject payload = new JsonObject();
                payload["name"] = JsonValue.CreateStringValue(folderName.Trim());
                payload["mimeType"] = JsonValue.CreateStringValue("application/vnd.google-apps.folder");
                if (!string.IsNullOrWhiteSpace(parentFolderId))
                {
                    JsonArray parents = new JsonArray();
                    parents.Add(JsonValue.CreateStringValue(parentFolderId));
                    payload["parents"] = parents;
                }

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files"))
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

        public async Task<string> UploadFileToDriveAsync(AccountConfig acc, string clientId, string clientSecret, string parentFolderId, string fileName, string mimeType, byte[] data)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return "Google token expired.";
            if (data == null || data.Length == 0) return "Selected file is empty.";

            try
            {
                JsonObject meta = new JsonObject();
                meta["name"] = JsonValue.CreateStringValue(fileName ?? "upload.bin");
                if (!string.IsNullOrWhiteSpace(parentFolderId))
                {
                    JsonArray parents = new JsonArray();
                    parents.Add(JsonValue.CreateStringValue(parentFolderId));
                    meta["parents"] = parents;
                }

                string ct = string.IsNullOrWhiteSpace(mimeType) ? "application/octet-stream" : mimeType;

                if (data.Length <= 4 * 1024 * 1024)
                {
                    string boundary = "mw_gd_" + Guid.NewGuid().ToString("N");
                    byte[] headerBytes = Encoding.UTF8.GetBytes(
                        "--" + boundary + "\r\n"
                        + "Content-Type: application/json; charset=UTF-8\r\n\r\n"
                        + meta.Stringify() + "\r\n"
                        + "--" + boundary + "\r\n"
                        + "Content-Type: " + ct + "\r\n\r\n");
                    byte[] footerBytes = Encoding.UTF8.GetBytes("\r\n--" + boundary + "--\r\n");
                    byte[] bodyBytes = new byte[headerBytes.Length + data.Length + footerBytes.Length];
                    Buffer.BlockCopy(headerBytes, 0, bodyBytes, 0, headerBytes.Length);
                    Buffer.BlockCopy(data, 0, bodyBytes, headerBytes.Length, data.Length);
                    Buffer.BlockCopy(footerBytes, 0, bodyBytes, headerBytes.Length + data.Length, footerBytes.Length);

                    using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart"))
                    {
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                        req.Content = new ByteArrayContent(bodyBytes);
                        req.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/related; boundary=" + boundary);
                        using (HttpResponseMessage resp = await _http.SendAsync(req))
                        {
                            if (resp.IsSuccessStatusCode) return string.Empty;
                            string err = await resp.Content.ReadAsStringAsync();
                            return "Google Drive upload failed (" + (int)resp.StatusCode + "): " + TrimErr(err);
                        }
                    }
                }

                // Resumable upload for large files (> 4 MB)
                string sessionUri = string.Empty;
                using (HttpRequestMessage sReq = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable"))
                {
                    sReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                    sReq.Headers.Add("X-Upload-Content-Type", ct);
                    sReq.Headers.Add("X-Upload-Content-Length", data.Length.ToString());
                    sReq.Content = new StringContent(meta.Stringify(), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage sResp = await _http.SendAsync(sReq))
                    {
                        if (!sResp.IsSuccessStatusCode)
                        {
                            string sErr = await sResp.Content.ReadAsStringAsync();
                            return "Drive upload session failed (" + (int)sResp.StatusCode + "): " + TrimErr(sErr);
                        }
                        if (sResp.Headers.Location != null) sessionUri = sResp.Headers.Location.ToString();
                    }
                }
                if (string.IsNullOrEmpty(sessionUri)) return "Google Drive did not return upload session URL.";

                using (HttpRequestMessage pReq = new HttpRequestMessage(HttpMethod.Put, sessionUri))
                {
                    pReq.Content = new ByteArrayContent(data);
                    pReq.Content.Headers.ContentType = new MediaTypeHeaderValue(ct);
                    using (HttpResponseMessage pResp = await _http.SendAsync(pReq))
                    {
                        if (pResp.IsSuccessStatusCode) return string.Empty;
                        string pErr = await pResp.Content.ReadAsStringAsync();
                        return "Drive upload failed (" + (int)pResp.StatusCode + "): " + TrimErr(pErr);
                    }
                }
            }
            catch (Exception ex)
            {
                return "Google Drive upload error: " + ex.Message;
            }
        }

        public async Task<byte[]> DownloadDriveFileAsync(AccountConfig acc, string clientId, string clientSecret, string fileId, string exportMimeType)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return null;
            try
            {
                string url = string.IsNullOrWhiteSpace(exportMimeType)
                    ? "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(fileId) + "?alt=media"
                    : "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(fileId) + "/export?mimeType=" + Uri.EscapeDataString(exportMimeType);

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

        public async Task<bool> TrashDriveFileAsync(AccountConfig acc, string clientId, string clientSecret, string fileId)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return false;
            JsonObject payload = new JsonObject();
            payload["trashed"] = JsonValue.CreateBooleanValue(true);
            using (HttpRequestMessage req = new HttpRequestMessage(new HttpMethod("PATCH"), "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(fileId)))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
        }

        // ==================== GOOGLE CLOUD NOTES (Metro Notes folder in Drive) ====================
        private async Task<string> EnsureMetroNotesFolderIdAsync(AccountConfig acc)
        {
            string q = "name='Metro Notes' and mimeType='application/vnd.google-apps.folder' and trashed=false";
            string url = "https://www.googleapis.com/drive/v3/files?pageSize=5&fields=" + Uri.EscapeDataString("files(id,name)") + "&q=" + Uri.EscapeDataString(q);
            string json = await GetJsonAsync(url, acc.AccessToken);
            if (!string.IsNullOrEmpty(json))
            {
                JsonObject root = JsonObject.Parse(json);
                if (root.ContainsKey("files") && root["files"].ValueType == JsonValueType.Array)
                {
                    JsonArray arr = root["files"].GetArray();
                    if (arr.Count > 0) return GetStr(arr[0].GetObject(), "id", string.Empty);
                }
            }
            JsonObject payload = new JsonObject();
            payload["name"] = JsonValue.CreateStringValue("Metro Notes");
            payload["mimeType"] = JsonValue.CreateStringValue("application/vnd.google-apps.folder");
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acc.AccessToken);
                req.Content = new StringContent(payload.Stringify(), Encoding.UTF8, "application/json");
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    if (!resp.IsSuccessStatusCode) return string.Empty;
                    string body = await resp.Content.ReadAsStringAsync();
                    return GetStr(JsonObject.Parse(body), "id", string.Empty);
                }
            }
        }

        public async Task<List<NoteItem>> FetchGoogleNotesAsync(AccountConfig acc, string clientId, string clientSecret)
        {
            List<NoteItem> list = new List<NoteItem>();
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return list;
            try
            {
                string folderQ = "name='Metro Notes' and mimeType='application/vnd.google-apps.folder' and trashed=false";
                string fJson = await GetJsonAsync("https://www.googleapis.com/drive/v3/files?pageSize=5&fields=" + Uri.EscapeDataString("files(id)") + "&q=" + Uri.EscapeDataString(folderQ), acc.AccessToken);
                if (string.IsNullOrEmpty(fJson)) return list;
                JsonObject fRoot = JsonObject.Parse(fJson);
                if (!fRoot.ContainsKey("files") || fRoot["files"].ValueType != JsonValueType.Array) return list;
                JsonArray fArr = fRoot["files"].GetArray();
                if (fArr.Count == 0) return list;
                string folderId = GetStr(fArr[0].GetObject(), "id", string.Empty);
                if (string.IsNullOrEmpty(folderId)) return list;

                string nUrl = "https://www.googleapis.com/drive/v3/files?pageSize=100&orderBy=modifiedTime desc&fields="
                    + Uri.EscapeDataString("files(id,name,modifiedTime)")
                    + "&q=" + Uri.EscapeDataString("'" + folderId + "' in parents and trashed=false");
                string nJson = await GetJsonAsync(nUrl, acc.AccessToken);
                if (string.IsNullOrEmpty(nJson)) return list;
                JsonObject nRoot = JsonObject.Parse(nJson);
                if (!nRoot.ContainsKey("files") || nRoot["files"].ValueType != JsonValueType.Array) return list;
                JsonArray nArr = nRoot["files"].GetArray();
                for (int i = 0; i < nArr.Count; i++)
                {
                    JsonObject f = nArr[i].GetObject();
                    string rawName = GetStr(f, "name", "Metro Note");
                    string title = rawName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? rawName.Substring(0, rawName.Length - 4) : rawName;
                    string modRaw = GetStr(f, "modifiedTime", string.Empty);
                    string modText = string.Empty;
                    DateTimeOffset dto;
                    if (DateTimeOffset.TryParse(modRaw, out dto)) modText = dto.ToLocalTime().ToString("MMM d, h:mm tt");

                    list.Add(new NoteItem
                    {
                        Id = GetStr(f, "id", string.Empty),
                        AccountId = acc.Id,
                        Title = title,
                        SectionName = "Metro Notes (Drive)",
                        ModifiedText = modText,
                        Source = "Google Drive"
                    });
                }
            }
            catch { }
            return list;
        }

        public async Task<string> FetchGoogleNoteContentAsync(AccountConfig acc, string clientId, string clientSecret, string fileId)
        {
            byte[] bytes = await DownloadDriveFileAsync(acc, clientId, clientSecret, fileId, string.Empty);
            if (bytes == null) return "(Could not load note from Google Drive.)";
            return Encoding.UTF8.GetString(bytes);
        }

        public async Task<string> CreateGoogleNoteAsync(AccountConfig acc, string clientId, string clientSecret, string title, string bodyText)
        {
            if (!await EnsureValidTokenAsync(acc, clientId, clientSecret)) return "Google token expired.";
            string folderId = await EnsureMetroNotesFolderIdAsync(acc);
            if (string.IsNullOrEmpty(folderId)) return "Could not create Metro Notes folder in Google Drive.";
            string fileName = (string.IsNullOrWhiteSpace(title) ? "Metro Note" : title.Trim()) + ".txt";
            byte[] data = Encoding.UTF8.GetBytes(bodyText ?? string.Empty);
            return await UploadFileToDriveAsync(acc, clientId, clientSecret, folderId, fileName, "text/plain", data);
        }

        private static string FormatDriveSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1024L * 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("F1") + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("F2") + " GB";
        }

        private static MailMessageItem ParseGmailMessage(string json, AccountConfig acc, string folder)
        {
            JsonObject jo = JsonObject.Parse(json);
            MailMessageItem msg = new MailMessageItem
            {
                Uid = GetStr(jo, "id", string.Empty),
                AccountId = acc.Id,
                AccountEmail = acc.Email,
                AccountColor = acc.ColorHex,
                Folder = string.IsNullOrEmpty(folder) ? "INBOX" : folder,
                Snippet = System.Net.WebUtility.HtmlDecode(GetStr(jo, "snippet", string.Empty)),
                IsRead = true,
                IsStarred = false
            };

            string internalDate = GetStr(jo, "internalDate", string.Empty);
            long ms;
            if (long.TryParse(internalDate, out ms))
            {
                DateTimeOffset dto = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(ms);
                msg.DateUtcTicks = dto.UtcTicks;
                msg.DateText = FormatShortDate(dto.ToLocalTime());
            }

            if (jo.ContainsKey("labelIds") && jo["labelIds"].ValueType == JsonValueType.Array)
            {
                JsonArray labels = jo["labelIds"].GetArray();
                for (int i = 0; i < labels.Count; i++)
                {
                    string lbl = labels[i].GetString();
                    if (lbl == "UNREAD") msg.IsRead = false;
                    if (lbl == "STARRED") msg.IsStarred = true;
                }
            }

            if (jo.ContainsKey("payload") && jo["payload"].ValueType == JsonValueType.Object)
            {
                JsonObject payload = jo["payload"].GetObject();
                if (payload.ContainsKey("headers") && payload["headers"].ValueType == JsonValueType.Array)
                {
                    JsonArray hdrs = payload["headers"].GetArray();
                    for (int i = 0; i < hdrs.Count; i++)
                    {
                        JsonObject h = hdrs[i].GetObject();
                        string name = GetStr(h, "name", string.Empty);
                        string val = GetStr(h, "value", string.Empty);
                        if (string.Equals(name, "From", StringComparison.OrdinalIgnoreCase)) msg.From = val;
                        else if (string.Equals(name, "To", StringComparison.OrdinalIgnoreCase)) msg.To = val;
                        else if (string.Equals(name, "Cc", StringComparison.OrdinalIgnoreCase)) msg.Cc = val;
                        else if (string.Equals(name, "Subject", StringComparison.OrdinalIgnoreCase)) msg.Subject = string.IsNullOrWhiteSpace(val) ? "(No subject)" : val;
                        else if (string.Equals(name, "List-Unsubscribe", StringComparison.OrdinalIgnoreCase)) msg.ListUnsubscribe = val;
                    }
                }

                string plain = string.Empty;
                string html = string.Empty;
                List<EmailAttachmentItem> atts = new List<EmailAttachmentItem>();
                ExtractGmailParts(payload, ref plain, ref html, atts);
                msg.BodyText = !string.IsNullOrEmpty(plain) ? plain : msg.Snippet;
                msg.BodyHtml = html;
                msg.Attachments = atts;
                bool hasNonInline = false;
                for (int k = 0; k < atts.Count; k++) { if (!atts[k].IsInline) { hasNonInline = true; break; } }
                msg.HasAttachments = hasNonInline;
            }
            return msg;
        }

        private static void ExtractGmailParts(JsonObject part, ref string plain, ref string html, List<EmailAttachmentItem> attachments)
        {
            string mimeType = GetStr(part, "mimeType", string.Empty);
            string filename = GetStr(part, "filename", string.Empty);
            string contentId = string.Empty;
            bool isInline = false;

            if (part.ContainsKey("headers") && part["headers"].ValueType == JsonValueType.Array)
            {
                JsonArray ph = part["headers"].GetArray();
                for (int i = 0; i < ph.Count; i++)
                {
                    if (ph[i].ValueType != JsonValueType.Object) continue;
                    JsonObject h = ph[i].GetObject();
                    string hn = GetStr(h, "name", string.Empty);
                    string hv = GetStr(h, "value", string.Empty);
                    if (string.Equals(hn, "Content-ID", StringComparison.OrdinalIgnoreCase))
                    {
                        contentId = hv.Trim().Trim('<', '>').Trim();
                    }
                    else if (string.Equals(hn, "Content-Disposition", StringComparison.OrdinalIgnoreCase))
                    {
                        if (hv.IndexOf("inline", StringComparison.OrdinalIgnoreCase) >= 0) isInline = true;
                    }
                }
            }
            if (!string.IsNullOrEmpty(contentId)) isInline = true;

            if (part.ContainsKey("body") && part["body"].ValueType == JsonValueType.Object)
            {
                JsonObject bodyObj = part["body"].GetObject();
                string attId = GetStr(bodyObj, "attachmentId", string.Empty);
                int attSize = GetInt(bodyObj, "size", 0);
                string data = GetStr(bodyObj, "data", string.Empty);

                bool isImagePart = mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(attId) && (!string.IsNullOrEmpty(filename) || !string.IsNullOrEmpty(contentId) || isImagePart))
                {
                    attachments.Add(new EmailAttachmentItem
                    {
                        AttachmentId = attId,
                        FileName = string.IsNullOrEmpty(filename) ? (string.IsNullOrEmpty(contentId) ? "inline_image" : contentId) : filename,
                        MimeType = string.IsNullOrEmpty(mimeType) ? "application/octet-stream" : mimeType,
                        SizeBytes = attSize,
                        ContentId = contentId,
                        IsInline = isInline
                    });
                }
                else if (!string.IsNullOrEmpty(data) && isImagePart && !string.IsNullOrEmpty(contentId))
                {
                    byte[] rawImg = DecodeBase64UrlBytes(data);
                    if (rawImg != null && rawImg.Length > 0)
                    {
                        attachments.Add(new EmailAttachmentItem
                        {
                            AttachmentId = string.Empty,
                            FileName = string.IsNullOrEmpty(filename) ? contentId : filename,
                            MimeType = mimeType,
                            SizeBytes = rawImg.Length,
                            ContentId = contentId,
                            IsInline = true,
                            InlineData = rawImg
                        });
                    }
                }

                if (!string.IsNullOrEmpty(data))
                {
                    if (mimeType.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(plain))
                    {
                        plain = DecodeBase64Url(data);
                    }
                    else if (mimeType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(html))
                    {
                        html = DecodeBase64Url(data);
                    }
                }
            }

            if (part.ContainsKey("parts") && part["parts"].ValueType == JsonValueType.Array)
            {
                JsonArray parts = part["parts"].GetArray();
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i].ValueType == JsonValueType.Object)
                    {
                        ExtractGmailParts(parts[i].GetObject(), ref plain, ref html, attachments);
                    }
                }
            }
        }

        private static byte[] DecodeBase64UrlBytes(string input)
        {
            if (string.IsNullOrEmpty(input)) return null;
            try
            {
                string s = input.Replace('-', '+').Replace('_', '/');
                int mod = s.Length % 4;
                if (mod == 2) s += "==";
                else if (mod == 3) s += "=";
                return Convert.FromBase64String(s);
            }
            catch { return null; }
        }

        private static string DecodeBase64Url(string input)
        {
            try
            {
                string s = input.Replace('-', '+').Replace('_', '/');
                int mod = s.Length % 4;
                if (mod == 2) s += "==";
                else if (mod == 3) s += "=";
                byte[] bytes = Convert.FromBase64String(s);
                return Encoding.UTF8.GetString(bytes);
            }
            catch { return string.Empty; }
        }

        private static string MapFolderToGmailLabel(string folder)
        {
            if (string.IsNullOrEmpty(folder) || folder == "INBOX") return "INBOX";
            if (folder == "SENT") return "SENT";
            if (folder == "STARRED") return "STARRED";
            if (folder == "DRAFTS") return "DRAFT";
            if (folder == "TRASH") return "TRASH";
            return string.Empty; // ALL
        }

        private async Task<string> GetJsonAsync(string url, string accessToken)
        {
            LastError = string.Empty;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                using (HttpResponseMessage resp = await _http.SendAsync(req))
                {
                    string body = await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode)
                    {
                        LastError = "HTTP " + (int)resp.StatusCode + ": " + TrimErr(body);
                        return string.Empty;
                    }
                    return body;
                }
            }
        }

        private static string FormatShortDate(DateTimeOffset local)
        {
            if (local.Date == DateTime.Now.Date) return local.ToString("h:mm tt");
            if (local.Year == DateTime.Now.Year) return local.ToString("MMM d");
            return local.ToString("dd/MM/yy");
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
    }
}
