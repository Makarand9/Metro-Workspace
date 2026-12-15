using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MetroWorkspaceW10M.Models;
using Windows.Data.Json;
using Windows.Storage;

namespace MetroWorkspaceW10M.Services
{
    public class StorageService
    {
        private const string LegacyStoreFileName = "metro_workspace_store_v1.json";
        private const string AccountsFileName = "metro_workspace_accounts_v1.json";
        private const string AccountsBackupFileName = "metro_workspace_accounts_v1.json.bak";
        private const string CacheFileName = "metro_workspace_cache_v1.json";

        private static readonly SemaphoreSlim _ioLock = new SemaphoreSlim(1, 1);
        public WorkspaceStoreData Data { get; private set; }
        public string LastStorageError { get; private set; }

        public StorageService()
        {
            Data = new WorkspaceStoreData();
            LastStorageError = string.Empty;
        }

        public async Task LoadAsync()
        {
            await _ioLock.WaitAsync();
            try
            {
                StorageFolder folder = ApplicationData.Current.LocalFolder;
                WorkspaceStoreData loaded = new WorkspaceStoreData();

                bool loadedAccounts = await TryLoadAccountsFileAsync(folder, AccountsFileName, loaded);
                if (!loadedAccounts)
                {
                    loadedAccounts = await TryLoadAccountsFileAsync(folder, AccountsBackupFileName, loaded);
                }

                bool loadedCache = await TryLoadCacheFileAsync(folder, CacheFileName, loaded);

                if (!loadedAccounts || !loadedCache)
                {
                    await TryMigrateFromLegacyStoreAsync(folder, loaded, !loadedAccounts, !loadedCache);
                }

                Data = loaded;
                LastStorageError = string.Empty;
            }
            catch (Exception ex)
            {
                LastStorageError = ex.Message;
            }
            finally
            {
                _ioLock.Release();
            }
        }

        private async Task<bool> TryLoadAccountsFileAsync(StorageFolder folder, string fileName, WorkspaceStoreData target)
        {
            try
            {
                IStorageItem item = await folder.TryGetItemAsync(fileName);
                StorageFile file = item as StorageFile;
                if (file == null) return false;
                string raw = await FileIO.ReadTextAsync(file);
                if (string.IsNullOrWhiteSpace(raw)) return false;

                JsonObject root = JsonObject.Parse(raw);
                ParseSettingsAndAccounts(root, target);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private async Task<bool> TryLoadCacheFileAsync(StorageFolder folder, string fileName, WorkspaceStoreData target)
        {
            try
            {
                IStorageItem item = await folder.TryGetItemAsync(fileName);
                StorageFile file = item as StorageFile;
                if (file == null) return false;
                string raw = await FileIO.ReadTextAsync(file);
                if (string.IsNullOrWhiteSpace(raw)) return false;

                JsonObject root = JsonObject.Parse(raw);
                ParseCacheCollections(root, target);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private async Task TryMigrateFromLegacyStoreAsync(StorageFolder folder, WorkspaceStoreData target, bool needAccounts, bool needCache)
        {
            try
            {
                IStorageItem item = await folder.TryGetItemAsync(LegacyStoreFileName);
                StorageFile file = item as StorageFile;
                if (file == null) return;
                string raw = await FileIO.ReadTextAsync(file);
                if (string.IsNullOrWhiteSpace(raw)) return;

                JsonObject root = JsonObject.Parse(raw);
                if (needAccounts) ParseSettingsAndAccounts(root, target);
                if (needCache) ParseCacheCollections(root, target);
            }
            catch
            {
            }
        }

        private static void ParseSettingsAndAccounts(JsonObject root, WorkspaceStoreData loaded)
        {
            if (root.ContainsKey("settings") && root["settings"].ValueType == JsonValueType.Object)
            {
                JsonObject s = root["settings"].GetObject();
                loaded.Settings.Theme = GetStr(s, "theme", "AMOLED Black");
                loaded.Settings.AccentHex = GetStr(s, "accentHex", "#00ABA9");
                loaded.Settings.GoogleClientId = GetStr(s, "googleClientId", string.Empty);
                loaded.Settings.GoogleClientSecret = GetStr(s, "googleClientSecret", string.Empty);
                loaded.Settings.MicrosoftClientId = GetStr(s, "microsoftClientId", string.Empty);
                loaded.Settings.DefaultSyncDays = GetInt(s, "defaultSyncDays", 90);
                loaded.Settings.DefaultMaxMessages = GetInt(s, "defaultMaxMessages", 50);
                loaded.Settings.AutoRefreshMinutes = GetInt(s, "autoRefreshMinutes", 15);
                loaded.Settings.AutoLoadRemoteImages = GetBool(s, "autoLoadRemoteImages", true);
                loaded.Settings.ShowSnippets = GetBool(s, "showSnippets", true);
                loaded.Settings.CompactList = GetBool(s, "compactList", false);
                loaded.Settings.MarkReadOnOpen = GetBool(s, "markReadOnOpen", true);
                loaded.Settings.ConfirmBeforeDelete = GetBool(s, "confirmBeforeDelete", true);
                loaded.Settings.EnableLiveTiles = GetBool(s, "enableLiveTiles", true);
                loaded.Settings.EnableToastNotifications = GetBool(s, "enableToastNotifications", true);
                loaded.Settings.FontSize = GetStr(s, "fontSize", "Normal");
                loaded.Settings.DefaultSignature = GetStr(s, "defaultSignature", "Sent from Metro Workspace on Windows 10 Mobile");
            }

            if (root.ContainsKey("accounts") && root["accounts"].ValueType == JsonValueType.Array)
            {
                JsonArray arr = root["accounts"].GetArray();
                loaded.Accounts.Clear();
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].ValueType != JsonValueType.Object) continue;
                    JsonObject a = arr[i].GetObject();
                    AccountConfig acc = new AccountConfig
                    {
                        Id = GetStr(a, "id", Guid.NewGuid().ToString("N")),
                        DisplayName = GetStr(a, "displayName", string.Empty),
                        Email = GetStr(a, "email", string.Empty),
                        Provider = GetStr(a, "provider", "CustomImap"),
                        ColorHex = GetStr(a, "colorHex", "#0078D7"),
                        Protocol = GetStr(a, "protocol", "IMAP4"),
                        IncomingHost = GetStr(a, "incomingHost", string.Empty),
                        IncomingPort = GetInt(a, "incomingPort", 993),
                        IncomingSsl = GetBool(a, "incomingSsl", true),
                        OutgoingHost = GetStr(a, "outgoingHost", string.Empty),
                        OutgoingPort = GetInt(a, "outgoingPort", 465),
                        OutgoingSsl = GetBool(a, "outgoingSsl", true),
                        OutgoingStartTls = GetBool(a, "outgoingStartTls", false),
                        Username = GetStr(a, "username", string.Empty),
                        Password = GetStr(a, "password", string.Empty),
                        AccessToken = GetStr(a, "accessToken", string.Empty),
                        RefreshToken = GetStr(a, "refreshToken", string.Empty),
                        TokenExpiryUtcTicks = GetLong(a, "tokenExpiryUtcTicks", 0),
                        SyncDays = GetInt(a, "syncDays", 0),
                        MaxMessages = GetInt(a, "maxMessages", 0),
                        SyncEmail = GetBool(a, "syncEmail", true),
                        SyncContacts = GetBool(a, "syncContacts", true),
                        SyncCalendar = GetBool(a, "syncCalendar", true),
                        SyncTasks = GetBool(a, "syncTasks", true),
                        Signature = GetStr(a, "signature", string.Empty),
                        Enabled = GetBool(a, "enabled", true)
                    };
                    loaded.Accounts.Add(acc);
                }
            }
        }

        private static void ParseCacheCollections(JsonObject root, WorkspaceStoreData loaded)
        {
            if (root.ContainsKey("messages") && root["messages"].ValueType == JsonValueType.Array)
            {
                JsonArray arr = root["messages"].GetArray();
                loaded.Messages.Clear();
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].ValueType != JsonValueType.Object) continue;
                    JsonObject m = arr[i].GetObject();
                    MailMessageItem msgItem = new MailMessageItem
                    {
                        Uid = GetStr(m, "uid", string.Empty),
                        AccountId = GetStr(m, "accountId", string.Empty),
                        AccountEmail = GetStr(m, "accountEmail", string.Empty),
                        AccountColor = GetStr(m, "accountColor", "#0078D7"),
                        Folder = GetStr(m, "folder", "INBOX"),
                        From = GetStr(m, "from", string.Empty),
                        To = GetStr(m, "to", string.Empty),
                        Cc = GetStr(m, "cc", string.Empty),
                        Subject = GetStr(m, "subject", "(No subject)"),
                        DateText = GetStr(m, "dateText", string.Empty),
                        DateUtcTicks = GetLong(m, "dateUtcTicks", 0),
                        Snippet = GetStr(m, "snippet", string.Empty),
                        BodyText = GetStr(m, "bodyText", string.Empty),
                        BodyHtml = GetStr(m, "bodyHtml", string.Empty),
                        IsRead = GetBool(m, "isRead", false),
                        IsStarred = GetBool(m, "isStarred", false),
                        HasAttachments = GetBool(m, "hasAttachments", false)
                    };
                    if (m.ContainsKey("attachments") && m["attachments"].ValueType == JsonValueType.Array)
                    {
                        JsonArray attArr = m["attachments"].GetArray();
                        for (int ai = 0; ai < attArr.Count; ai++)
                        {
                            if (attArr[ai].ValueType != JsonValueType.Object) continue;
                            JsonObject ao = attArr[ai].GetObject();
                            msgItem.Attachments.Add(new EmailAttachmentItem
                            {
                                AttachmentId = GetStr(ao, "attachmentId", string.Empty),
                                FileName = GetStr(ao, "fileName", "attachment.bin"),
                                MimeType = GetStr(ao, "mimeType", "application/octet-stream"),
                                SizeBytes = GetLong(ao, "sizeBytes", 0)
                            });
                        }
                    }
                    loaded.Messages.Add(msgItem);
                }
            }

            if (root.ContainsKey("contacts") && root["contacts"].ValueType == JsonValueType.Array)
            {
                JsonArray arr = root["contacts"].GetArray();
                loaded.Contacts.Clear();
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].ValueType != JsonValueType.Object) continue;
                    JsonObject c = arr[i].GetObject();
                    loaded.Contacts.Add(new ContactItem
                    {
                        Id = GetStr(c, "id", string.Empty),
                        AccountId = GetStr(c, "accountId", string.Empty),
                        DisplayName = GetStr(c, "displayName", string.Empty),
                        Email = GetStr(c, "email", string.Empty),
                        Phone = GetStr(c, "phone", string.Empty),
                        Organization = GetStr(c, "organization", string.Empty),
                        Source = GetStr(c, "source", "Google")
                    });
                }
            }

            if (root.ContainsKey("events") && root["events"].ValueType == JsonValueType.Array)
            {
                JsonArray arr = root["events"].GetArray();
                loaded.Events.Clear();
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].ValueType != JsonValueType.Object) continue;
                    JsonObject ev = arr[i].GetObject();
                    loaded.Events.Add(new CalendarEventItem
                    {
                        Id = GetStr(ev, "id", string.Empty),
                        AccountId = GetStr(ev, "accountId", string.Empty),
                        Title = GetStr(ev, "title", "(Untitled Event)"),
                        StartText = GetStr(ev, "startText", string.Empty),
                        EndText = GetStr(ev, "endText", string.Empty),
                        StartUtcTicks = GetLong(ev, "startUtcTicks", 0),
                        Location = GetStr(ev, "location", string.Empty),
                        Description = GetStr(ev, "description", string.Empty),
                        IsAllDay = GetBool(ev, "isAllDay", false),
                        Source = GetStr(ev, "source", "Google"),
                        ColorHex = GetStr(ev, "colorHex", "#0078D7")
                    });
                }
            }

            if (root.ContainsKey("tasks") && root["tasks"].ValueType == JsonValueType.Array)
            {
                JsonArray arr = root["tasks"].GetArray();
                loaded.Tasks.Clear();
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].ValueType != JsonValueType.Object) continue;
                    JsonObject tk = arr[i].GetObject();
                    loaded.Tasks.Add(new TaskItem
                    {
                        Id = GetStr(tk, "id", string.Empty),
                        AccountId = GetStr(tk, "accountId", string.Empty),
                        ListId = GetStr(tk, "listId", "@default"),
                        Title = GetStr(tk, "title", string.Empty),
                        Notes = GetStr(tk, "notes", string.Empty),
                        DueText = GetStr(tk, "dueText", string.Empty),
                        IsCompleted = GetBool(tk, "isCompleted", false),
                        Source = GetStr(tk, "source", "Google")
                    });
                }
            }

            if (root.ContainsKey("notes") && root["notes"].ValueType == JsonValueType.Array)
            {
                JsonArray arr = root["notes"].GetArray();
                loaded.Notes.Clear();
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].ValueType != JsonValueType.Object) continue;
                    JsonObject n = arr[i].GetObject();
                    loaded.Notes.Add(new NoteItem
                    {
                        Id = GetStr(n, "id", string.Empty),
                        AccountId = GetStr(n, "accountId", string.Empty),
                        Title = GetStr(n, "title", "(Untitled Note)"),
                        SectionName = GetStr(n, "sectionName", "Quick Notes"),
                        ModifiedText = GetStr(n, "modifiedText", string.Empty),
                        ContentText = GetStr(n, "contentText", string.Empty),
                        Source = GetStr(n, "source", "OneNote")
                    });
                }
            }

            if (root.ContainsKey("driveItems") && root["driveItems"].ValueType == JsonValueType.Array)
            {
                JsonArray arr = root["driveItems"].GetArray();
                loaded.DriveItems.Clear();
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].ValueType != JsonValueType.Object) continue;
                    JsonObject d = arr[i].GetObject();
                    loaded.DriveItems.Add(new OneDriveItem
                    {
                        Id = GetStr(d, "id", string.Empty),
                        AccountId = GetStr(d, "accountId", string.Empty),
                        Name = GetStr(d, "name", string.Empty),
                        IsFolder = GetBool(d, "isFolder", false),
                        SizeBytes = GetLong(d, "sizeBytes", 0),
                        SizeText = GetStr(d, "sizeText", string.Empty),
                        ModifiedText = GetStr(d, "modifiedText", string.Empty),
                        ParentId = GetStr(d, "parentId", string.Empty),
                        WebUrl = GetStr(d, "webUrl", string.Empty),
                        Provider = GetStr(d, "provider", "GoogleDrive"),
                        MimeType = GetStr(d, "mimeType", string.Empty)
                    });
                }
            }
        }

        public async Task SaveAsync(bool allowEmptyAccounts = false)
        {
            await _ioLock.WaitAsync();
            try
            {
                StorageFolder folder = ApplicationData.Current.LocalFolder;

                bool canWriteAccounts = allowEmptyAccounts || Data.Accounts.Count > 0 || (await folder.TryGetItemAsync(AccountsFileName)) == null;
                if (canWriteAccounts)
                {
                    string accountsJson = await Task.Run(() => BuildAccountsJson().Stringify());
                    await WriteAtomicAsync(folder, AccountsFileName, accountsJson);
                    if (Data.Accounts.Count > 0 || allowEmptyAccounts)
                    {
                        await WriteAtomicAsync(folder, AccountsBackupFileName, accountsJson);
                    }
                }

                string cacheJson = await Task.Run(() => BuildCacheJson().Stringify());
                await WriteAtomicAsync(folder, CacheFileName, cacheJson);
                LastStorageError = string.Empty;
            }
            catch (Exception ex)
            {
                LastStorageError = ex.Message;
            }
            finally
            {
                _ioLock.Release();
            }
        }

        public async Task SaveAccountsOnlyAsync(bool allowEmptyAccounts = false)
        {
            await _ioLock.WaitAsync();
            try
            {
                StorageFolder folder = ApplicationData.Current.LocalFolder;
                bool canWriteAccounts = allowEmptyAccounts || Data.Accounts.Count > 0 || (await folder.TryGetItemAsync(AccountsFileName)) == null;
                if (!canWriteAccounts) return;

                string accountsJson = await Task.Run(() => BuildAccountsJson().Stringify());
                await WriteAtomicAsync(folder, AccountsFileName, accountsJson);
                if (Data.Accounts.Count > 0 || allowEmptyAccounts)
                {
                    await WriteAtomicAsync(folder, AccountsBackupFileName, accountsJson);
                }
                LastStorageError = string.Empty;
            }
            catch (Exception ex)
            {
                LastStorageError = ex.Message;
            }
            finally
            {
                _ioLock.Release();
            }
        }

        private static async Task WriteAtomicAsync(StorageFolder folder, string targetFileName, string content)
        {
            if (string.IsNullOrEmpty(content)) return;
            string tmpName = targetFileName + ".tmp";
            StorageFile tmpFile = await folder.CreateFileAsync(tmpName, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(tmpFile, content);
            await tmpFile.RenameAsync(targetFileName, NameCollisionOption.ReplaceExisting);
        }

        private JsonObject BuildAccountsJson()
        {
            JsonObject root = new JsonObject();

            JsonObject s = new JsonObject();
            s["theme"] = JsonValue.CreateStringValue(Data.Settings.Theme ?? "AMOLED Black");
            s["accentHex"] = JsonValue.CreateStringValue(Data.Settings.AccentHex ?? "#00ABA9");
            s["googleClientId"] = JsonValue.CreateStringValue(Data.Settings.GoogleClientId ?? string.Empty);
            s["googleClientSecret"] = JsonValue.CreateStringValue(Data.Settings.GoogleClientSecret ?? string.Empty);
            s["microsoftClientId"] = JsonValue.CreateStringValue(Data.Settings.MicrosoftClientId ?? string.Empty);
            s["defaultSyncDays"] = JsonValue.CreateNumberValue(Data.Settings.DefaultSyncDays);
            s["defaultMaxMessages"] = JsonValue.CreateNumberValue(Data.Settings.DefaultMaxMessages);
            s["autoRefreshMinutes"] = JsonValue.CreateNumberValue(Data.Settings.AutoRefreshMinutes);
            s["autoLoadRemoteImages"] = JsonValue.CreateBooleanValue(Data.Settings.AutoLoadRemoteImages);
            s["showSnippets"] = JsonValue.CreateBooleanValue(Data.Settings.ShowSnippets);
            s["compactList"] = JsonValue.CreateBooleanValue(Data.Settings.CompactList);
            s["markReadOnOpen"] = JsonValue.CreateBooleanValue(Data.Settings.MarkReadOnOpen);
            s["confirmBeforeDelete"] = JsonValue.CreateBooleanValue(Data.Settings.ConfirmBeforeDelete);
            s["enableLiveTiles"] = JsonValue.CreateBooleanValue(Data.Settings.EnableLiveTiles);
            s["enableToastNotifications"] = JsonValue.CreateBooleanValue(Data.Settings.EnableToastNotifications);
            s["fontSize"] = JsonValue.CreateStringValue(Data.Settings.FontSize ?? "Normal");
            s["defaultSignature"] = JsonValue.CreateStringValue(Data.Settings.DefaultSignature ?? string.Empty);
            root["settings"] = s;

            JsonArray accArr = new JsonArray();
            for (int i = 0; i < Data.Accounts.Count; i++)
            {
                AccountConfig acc = Data.Accounts[i];
                JsonObject a = new JsonObject();
                a["id"] = JsonValue.CreateStringValue(acc.Id ?? string.Empty);
                a["displayName"] = JsonValue.CreateStringValue(acc.DisplayName ?? string.Empty);
                a["email"] = JsonValue.CreateStringValue(acc.Email ?? string.Empty);
                a["provider"] = JsonValue.CreateStringValue(acc.Provider ?? "CustomImap");
                a["colorHex"] = JsonValue.CreateStringValue(acc.ColorHex ?? "#0078D7");
                a["protocol"] = JsonValue.CreateStringValue(acc.Protocol ?? "IMAP4");
                a["incomingHost"] = JsonValue.CreateStringValue(acc.IncomingHost ?? string.Empty);
                a["incomingPort"] = JsonValue.CreateNumberValue(acc.IncomingPort);
                a["incomingSsl"] = JsonValue.CreateBooleanValue(acc.IncomingSsl);
                a["outgoingHost"] = JsonValue.CreateStringValue(acc.OutgoingHost ?? string.Empty);
                a["outgoingPort"] = JsonValue.CreateNumberValue(acc.OutgoingPort);
                a["outgoingSsl"] = JsonValue.CreateBooleanValue(acc.OutgoingSsl);
                a["outgoingStartTls"] = JsonValue.CreateBooleanValue(acc.OutgoingStartTls);
                a["username"] = JsonValue.CreateStringValue(acc.Username ?? string.Empty);
                a["password"] = JsonValue.CreateStringValue(acc.Password ?? string.Empty);
                a["accessToken"] = JsonValue.CreateStringValue(acc.AccessToken ?? string.Empty);
                a["refreshToken"] = JsonValue.CreateStringValue(acc.RefreshToken ?? string.Empty);
                a["tokenExpiryUtcTicks"] = JsonValue.CreateStringValue(acc.TokenExpiryUtcTicks.ToString());
                a["syncDays"] = JsonValue.CreateNumberValue(acc.SyncDays);
                a["maxMessages"] = JsonValue.CreateNumberValue(acc.MaxMessages);
                a["syncEmail"] = JsonValue.CreateBooleanValue(acc.SyncEmail);
                a["syncContacts"] = JsonValue.CreateBooleanValue(acc.SyncContacts);
                a["syncCalendar"] = JsonValue.CreateBooleanValue(acc.SyncCalendar);
                a["syncTasks"] = JsonValue.CreateBooleanValue(acc.SyncTasks);
                a["signature"] = JsonValue.CreateStringValue(acc.Signature ?? string.Empty);
                a["enabled"] = JsonValue.CreateBooleanValue(acc.Enabled);
                accArr.Add(a);
            }
            root["accounts"] = accArr;
            return root;
        }

        private JsonObject BuildCacheJson()
        {
            JsonObject root = new JsonObject();

            JsonArray msgArr = new JsonArray();
            int msgCap = Math.Min(Data.Messages.Count, 250);
            for (int i = 0; i < msgCap; i++)
            {
                MailMessageItem m = Data.Messages[i];
                JsonObject jo = new JsonObject();
                jo["uid"] = JsonValue.CreateStringValue(m.Uid ?? string.Empty);
                jo["accountId"] = JsonValue.CreateStringValue(m.AccountId ?? string.Empty);
                jo["accountEmail"] = JsonValue.CreateStringValue(m.AccountEmail ?? string.Empty);
                jo["accountColor"] = JsonValue.CreateStringValue(m.AccountColor ?? "#0078D7");
                jo["folder"] = JsonValue.CreateStringValue(m.Folder ?? "INBOX");
                jo["from"] = JsonValue.CreateStringValue(m.From ?? string.Empty);
                jo["to"] = JsonValue.CreateStringValue(m.To ?? string.Empty);
                jo["cc"] = JsonValue.CreateStringValue(m.Cc ?? string.Empty);
                jo["subject"] = JsonValue.CreateStringValue(m.Subject ?? string.Empty);
                jo["dateText"] = JsonValue.CreateStringValue(m.DateText ?? string.Empty);
                jo["dateUtcTicks"] = JsonValue.CreateStringValue(m.DateUtcTicks.ToString());
                jo["snippet"] = JsonValue.CreateStringValue(m.Snippet ?? string.Empty);
                string bText = m.BodyText ?? string.Empty;
                if (bText.Length > 6000) bText = bText.Substring(0, 6000);
                string bHtml = m.BodyHtml ?? string.Empty;
                if (bHtml.Length > 16000) bHtml = bHtml.Substring(0, 16000);
                jo["bodyText"] = JsonValue.CreateStringValue(bText);
                jo["bodyHtml"] = JsonValue.CreateStringValue(bHtml);
                jo["isRead"] = JsonValue.CreateBooleanValue(m.IsRead);
                jo["isStarred"] = JsonValue.CreateBooleanValue(m.IsStarred);
                jo["hasAttachments"] = JsonValue.CreateBooleanValue(m.HasAttachments);
                if (m.Attachments != null && m.Attachments.Count > 0)
                {
                    JsonArray attArr = new JsonArray();
                    for (int ai = 0; ai < m.Attachments.Count; ai++)
                    {
                        EmailAttachmentItem at = m.Attachments[ai];
                        JsonObject ao = new JsonObject();
                        ao["attachmentId"] = JsonValue.CreateStringValue(at.AttachmentId ?? string.Empty);
                        ao["fileName"] = JsonValue.CreateStringValue(at.FileName ?? "attachment.bin");
                        ao["mimeType"] = JsonValue.CreateStringValue(at.MimeType ?? "application/octet-stream");
                        ao["sizeBytes"] = JsonValue.CreateNumberValue(at.SizeBytes);
                        attArr.Add(ao);
                    }
                    jo["attachments"] = attArr;
                }
                msgArr.Add(jo);
            }
            root["messages"] = msgArr;

            JsonArray conArr = new JsonArray();
            int conCap = Math.Min(Data.Contacts.Count, 1000);
            for (int i = 0; i < conCap; i++)
            {
                ContactItem c = Data.Contacts[i];
                JsonObject jo = new JsonObject();
                jo["id"] = JsonValue.CreateStringValue(c.Id ?? string.Empty);
                jo["accountId"] = JsonValue.CreateStringValue(c.AccountId ?? string.Empty);
                jo["displayName"] = JsonValue.CreateStringValue(c.DisplayName ?? string.Empty);
                jo["email"] = JsonValue.CreateStringValue(c.Email ?? string.Empty);
                jo["phone"] = JsonValue.CreateStringValue(c.Phone ?? string.Empty);
                jo["organization"] = JsonValue.CreateStringValue(c.Organization ?? string.Empty);
                jo["source"] = JsonValue.CreateStringValue(c.Source ?? "Google");
                conArr.Add(jo);
            }
            root["contacts"] = conArr;

            JsonArray evArr = new JsonArray();
            int evCap = Math.Min(Data.Events.Count, 500);
            for (int i = 0; i < evCap; i++)
            {
                CalendarEventItem ev = Data.Events[i];
                JsonObject jo = new JsonObject();
                jo["id"] = JsonValue.CreateStringValue(ev.Id ?? string.Empty);
                jo["accountId"] = JsonValue.CreateStringValue(ev.AccountId ?? string.Empty);
                jo["title"] = JsonValue.CreateStringValue(ev.Title ?? string.Empty);
                jo["startText"] = JsonValue.CreateStringValue(ev.StartText ?? string.Empty);
                jo["endText"] = JsonValue.CreateStringValue(ev.EndText ?? string.Empty);
                jo["startUtcTicks"] = JsonValue.CreateStringValue(ev.StartUtcTicks.ToString());
                jo["location"] = JsonValue.CreateStringValue(ev.Location ?? string.Empty);
                jo["description"] = JsonValue.CreateStringValue(ev.Description ?? string.Empty);
                jo["isAllDay"] = JsonValue.CreateBooleanValue(ev.IsAllDay);
                jo["source"] = JsonValue.CreateStringValue(ev.Source ?? "Google");
                jo["colorHex"] = JsonValue.CreateStringValue(ev.ColorHex ?? "#0078D7");
                evArr.Add(jo);
            }
            root["events"] = evArr;

            JsonArray tkArr = new JsonArray();
            int tkCap = Math.Min(Data.Tasks.Count, 500);
            for (int i = 0; i < tkCap; i++)
            {
                TaskItem tk = Data.Tasks[i];
                JsonObject jo = new JsonObject();
                jo["id"] = JsonValue.CreateStringValue(tk.Id ?? string.Empty);
                jo["accountId"] = JsonValue.CreateStringValue(tk.AccountId ?? string.Empty);
                jo["listId"] = JsonValue.CreateStringValue(tk.ListId ?? "@default");
                jo["title"] = JsonValue.CreateStringValue(tk.Title ?? string.Empty);
                jo["notes"] = JsonValue.CreateStringValue(tk.Notes ?? string.Empty);
                jo["dueText"] = JsonValue.CreateStringValue(tk.DueText ?? string.Empty);
                jo["isCompleted"] = JsonValue.CreateBooleanValue(tk.IsCompleted);
                jo["source"] = JsonValue.CreateStringValue(tk.Source ?? "Google");
                tkArr.Add(jo);
            }
            root["tasks"] = tkArr;

            JsonArray noteArr = new JsonArray();
            int noteCap = Math.Min(Data.Notes.Count, 250);
            for (int i = 0; i < noteCap; i++)
            {
                NoteItem n = Data.Notes[i];
                JsonObject jo = new JsonObject();
                jo["id"] = JsonValue.CreateStringValue(n.Id ?? string.Empty);
                jo["accountId"] = JsonValue.CreateStringValue(n.AccountId ?? string.Empty);
                jo["title"] = JsonValue.CreateStringValue(n.Title ?? string.Empty);
                jo["sectionName"] = JsonValue.CreateStringValue(n.SectionName ?? "Quick Notes");
                jo["modifiedText"] = JsonValue.CreateStringValue(n.ModifiedText ?? string.Empty);
                string ct = n.ContentText ?? string.Empty;
                if (ct.Length > 8000) ct = ct.Substring(0, 8000);
                jo["contentText"] = JsonValue.CreateStringValue(ct);
                jo["source"] = JsonValue.CreateStringValue(n.Source ?? "OneNote");
                noteArr.Add(jo);
            }
            root["notes"] = noteArr;

            JsonArray driveArr = new JsonArray();
            int driveCap = Math.Min(Data.DriveItems.Count, 500);
            for (int i = 0; i < driveCap; i++)
            {
                OneDriveItem d = Data.DriveItems[i];
                JsonObject o = new JsonObject();
                o["id"] = JsonValue.CreateStringValue(d.Id ?? string.Empty);
                o["accountId"] = JsonValue.CreateStringValue(d.AccountId ?? string.Empty);
                o["name"] = JsonValue.CreateStringValue(d.Name ?? string.Empty);
                o["isFolder"] = JsonValue.CreateBooleanValue(d.IsFolder);
                o["sizeBytes"] = JsonValue.CreateNumberValue(d.SizeBytes);
                o["sizeText"] = JsonValue.CreateStringValue(d.SizeText ?? string.Empty);
                o["modifiedText"] = JsonValue.CreateStringValue(d.ModifiedText ?? string.Empty);
                o["parentId"] = JsonValue.CreateStringValue(d.ParentId ?? string.Empty);
                o["webUrl"] = JsonValue.CreateStringValue(d.WebUrl ?? string.Empty);
                o["provider"] = JsonValue.CreateStringValue(d.Provider ?? "GoogleDrive");
                o["mimeType"] = JsonValue.CreateStringValue(d.MimeType ?? string.Empty);
                driveArr.Add(o);
            }
            root["driveItems"] = driveArr;
            return root;
        }

        public async Task<long> GetCacheSizeBytesAsync()
        {
            long total = 0;
            try
            {
                StorageFolder folder = ApplicationData.Current.LocalFolder;
                IStorageItem item1 = await folder.TryGetItemAsync(CacheFileName);
                if (item1 != null)
                {
                    var props = await item1.GetBasicPropertiesAsync();
                    total += (long)props.Size;
                }
                IStorageItem item2 = await folder.TryGetItemAsync(AccountsFileName);
                if (item2 != null)
                {
                    var props2 = await item2.GetBasicPropertiesAsync();
                    total += (long)props2.Size;
                }
            }
            catch { }
            return total;
        }

        public async Task ClearCachedContentAsync()
        {
            Data.Messages.Clear();
            Data.Contacts.Clear();
            Data.Events.Clear();
            Data.Tasks.Clear();
            Data.DriveItems.Clear();
            Data.Notes.Clear();
            await SaveAsync();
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
            if (o.ContainsKey(key))
            {
                if (o[key].ValueType == JsonValueType.String)
                {
                    long v;
                    if (long.TryParse(o[key].GetString(), out v)) return v;
                }
                else if (o[key].ValueType == JsonValueType.Number)
                {
                    return (long)o[key].GetNumber();
                }
            }
            return defVal;
        }

        private static bool GetBool(JsonObject o, string key, bool defVal)
        {
            if (o.ContainsKey(key) && o[key].ValueType == JsonValueType.Boolean) return o[key].GetBoolean();
            return defVal;
        }
    }
}
