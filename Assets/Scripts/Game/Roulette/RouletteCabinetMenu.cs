using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Scripting;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        [Serializable] private class MenuNode { public string path, title, image; }
        [Serializable] private class MenuLink { public string target, image; public float x,y,w,h; }
        [Serializable] private class MenuTopic { public string id, title, body; public MenuLink[] links; }
        [Serializable] private class MenuComponent { public string type, key, align; public int x, y; }
        [Serializable] private class MenuPage { public MenuComponent[] parts; }
        [Serializable] private class MenuReport { public string name, title, path, profile; public MenuPage[] pages; }
        [Serializable] private class MenuString { public string key, value; }
        [Serializable] private class MenuData
        {
            public MenuNode[] nodes;
            public MenuTopic[] topics;
            public MenuReport[] reports;
            public MenuString[] strings;
        }

        [Serializable] private class HelpLayout { public MenuTopic[] pages; }
        private MenuTopic[] helpPages;
        private MenuData cabinetData;
        private readonly Dictionary<string, MenuNode> cabinetNodes = new Dictionary<string, MenuNode>();
        private readonly Dictionary<string, MenuReport> cabinetReports = new Dictionary<string, MenuReport>();
        private readonly Dictionary<string, string> cabinetStrings = new Dictionary<string, string>();
        private readonly Dictionary<string, Texture2D[]> cabinetFrames = new Dictionary<string, Texture2D[]>();
        private readonly Dictionary<Text, MenuComponent> cabinetReportFields = new Dictionary<Text, MenuComponent>();
        private RectTransform cabinetScreen, cabinetOverlay;
        private bool cabinetPreviousMainRaycaster;
        private readonly Dictionary<string, int> cabinetMore = new Dictionary<string, int>();
        private string cabinetPath;
        private int cabinetPage;
        private Text cabinetLiveText;
        private Text cabinetDataStatus;
        private Button cabinetCashoutControl;
        private string cabinetPagePreview;
        private OriginalBitmapFont cabinetFont;
        private float lastCabinetSet = -10f;
        private bool cabinetSetHeld;
        private int cabinetInputLow, cabinetInputHigh, cabinetPrinterState, cabinetBillState;
        private float cabinetInputTime = -10;
        private int cabinetMasterVolume = -1;
        private bool cabinetMixer;
        private float cabinetRefreshAt;
        internal bool CabinetMenuActive { get { return cabinetScreen != null; } }
        private readonly List<GraphicRaycaster> cabinetPausedRaycasters = new List<GraphicRaycaster>();
        private const string CabinetResource = "CabinetMenu/";

        private static string MenuParent(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash <= 0 ? "" : path.Substring(0, slash);
        }

        private void LoadCabinetMenu()
        {
            if (cabinetData != null) return;
            if (UseBallyAlpha2Menu) { LoadBallyMenu(); return; }
            cabinetData = JsonUtility.FromJson<MenuData>(Resources.Load<TextAsset>(CabinetResource+"catalog").text);
            foreach (var n in cabinetData.nodes) cabinetNodes.Add(n.path,n);
            foreach (var entry in cabinetData.strings) cabinetStrings[entry.key] = entry.value;
            string profile = PlayerPrefs.GetString("CabinetReportProfile", "Standard");
            foreach (var report in cabinetData.reports.Where(r => r.profile == profile))
                foreach (string role in new[] {"/Operator/", "/Attendant/"})
                {
                    string path = role + report.path;
                    cabinetReports[path] = report;
                    for (string part = path; !cabinetNodes.ContainsKey(part); part = MenuParent(part))
                        cabinetNodes.Add(part, new MenuNode {path=part, title=part.Substring(part.LastIndexOf('/')+1), image="green-120x60"});
                }
            helpPages = JsonUtility.FromJson<HelpLayout>(Resources.Load<TextAsset>(CabinetResource+"help-layout").text).pages;
            cabinetFont = OriginalBitmapFont.Load("cabinet_arial_bold_8_black");
        }

        [Preserve] public void ReceiveCabinetSet(string unused)
        {
            if (portraitRoot == null || Time.unscaledTime-lastCabinetSet < .35f) return;
            lastCabinetSet = Time.unscaledTime;
            if (CabinetMenuActive) { CloseCabinetMenu(); return; }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (cabinetStarting || boardWheelPlaying || (board != null && board.Busy) || cabinetIntent != null) return;
            StopDeckActions();
            ReleaseDeckPointer(false);
#else
            if (!CanEnterPcOperatorPage() || PcGameOrdinaryInputBlocked || SourcePlayerInputs.Count != 0) return;
#endif
            LoadCabinetMenu();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            foreach (var caster in FindObjectsOfType<GraphicRaycaster>())
                if (caster.enabled && caster.GetComponent<Canvas>() != portraitCanvas)
                {
                    cabinetPausedRaycasters.Add(caster);
                    caster.enabled = false;
                }
            var mainCaster = portraitCanvas.GetComponent<GraphicRaycaster>();
            cabinetPreviousMainRaycaster = mainCaster.enabled;
            mainCaster.enabled = true;
#if UNITY_ANDROID && !UNITY_EDITOR
            cabinetLevel = 0;
            cabinetDigits = "";
#endif
            OpenCabinetPath("");
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private int cabinetLevel, cabinetLoginNonce, cabinetActiveToken;
        private string cabinetDigits = "";
        private float cabinetLoginDeadline, cabinetSessionDeadline;
        private Text cabinetLoginStatus;
        private bool CabinetPathAllowed(string path)
        {
            if (UseBallyAlpha2Menu)
                return cabinetLevel >= 1 && cabinetLevel <= 3 && Time.realtimeSinceStartup < cabinetSessionDeadline;
            if (cabinetLevel < 1 || cabinetLevel > 3 || Time.realtimeSinceStartup >= cabinetSessionDeadline) return false;
            string branch = cabinetLevel == 1 ? "/Attendant" : "/Operator";
            return path == branch || path.StartsWith(branch + "/", StringComparison.Ordinal);
        }

        private void DrawCabinetLogin()
        {
            cabinetLoginStatus = UiText(cabinetScreen,new Rect(45,25,650,70),"Enter password",32,Color.white);
            for (int i = 0; i < 10; i++)
            {
                string digit = ((i + 1) % 10).ToString();
                CabinetButton(new Rect(50 + i%3*135,115 + i/3*80,120,65),digit,"gold-120x60",() => {
                    if (cabinetLoginNonce != 0 || cabinetDigits.Length >= 9) return;
                    cabinetDigits += digit;
                    cabinetLoginStatus.text = new string('*',cabinetDigits.Length);
                });
            }
            CabinetButton(new Rect(185,355,120,65),"Clear","blue-panel",() => {
                if (cabinetLoginNonce != 0) return;
                cabinetDigits = ""; cabinetLoginStatus.text = "Enter password";
            });
            CabinetButton(new Rect(320,355,120,65),"Enter","blue-panel",SubmitCabinetLogin);
            // 临时绕过：SBox 板密码未知时直接进入后台菜单，拿到密码后可删除。
            CabinetButton(new Rect(455,355,120,65),"Skip","orange-120x60",SkipCabinetLogin);
            CabinetButton(new Rect(5,cabinetScreen.rect.height-65,120,60),"Return\nTo Game","gold-120x60",CloseCabinetMenu);
        }

        // 临时跳过密码校验：只把登录态提到 Operator，不伪造/发送 SBox 登录包。
        private void SkipCabinetLogin()
        {
            if (cabinetLoginNonce != 0)
            {
                cabinetLoginNonce = 0;
                cabinetDigits = "";
            }
            cabinetLevel = 3;
            cabinetActiveToken = 0;
            cabinetSessionDeadline = Time.realtimeSinceStartup + 3590f;
            if (cabinetLoginStatus) cabinetLoginStatus.text = "Operator";
            RecordBallyLocalLogin("Local Skip (no SBox PIN check)", 3);
            OpenCabinetPath(UseBallyAlpha2Menu ? "" : "/Operator");
            Debug.Log("ROULETTE_CABINET_SKIP_LOGIN: operator menu opened locally");
        }

        private void SubmitCabinetLogin()
        {
            int password;
            if (cabinetLoginNonce != 0) return;
            if (!int.TryParse(cabinetDigits,out password)) { CabinetLoginFailed("Enter a PIN"); return; }
            cabinetDigits = "";
            cabinetLoginNonce = UnityEngine.Random.Range(1,int.MaxValue);
            var packet = new Hal.SBoxPacket(20004,1,2,3);
            packet.data[0] = password;
            packet.data[2] = cabinetLoginNonce;
            cabinetLoginDeadline = Time.realtimeSinceStartup + 5f;
            cabinetLoginStatus.text = "Checking...";
            if (!Hal.SBoxIOStream.Write(packet)) CabinetLoginFailed("Board unavailable");
        }

        private void CabinetLoginFailed(string message)
        {
            cabinetLoginNonce = 0;
            cabinetLevel = 0;
            if (cabinetLoginStatus) cabinetLoginStatus.text = message;
            RecordBallyLocalError("PIN login", message);
        }

        private void CabinetLoginReply(Hal.SBoxPacket p)
        {
            if (!CabinetMenuActive || cabinetPath != "" || cabinetLoginNonce == 0 ||
                p.source != 2 || p.target != 1 || p.data == null || p.data.Length != 3 ||
                p.data[2] != cabinetLoginNonce || Time.realtimeSinceStartup >= cabinetLoginDeadline) return;
            if (p.data[0] != 0 || p.data[1] < 1 || p.data[1] > 3) { CabinetLoginFailed("Access denied"); return; }
            cabinetActiveToken = cabinetLoginNonce;
            cabinetLoginNonce = 0;
            cabinetLevel = p.data[1];
            cabinetSessionDeadline = Time.realtimeSinceStartup + 3590f;
            RecordBallyLocalLogin("SBox PIN (20004)", cabinetLevel);
            if (UseBallyAlpha2Menu) OpenCabinetPath("");
            else OpenCabinetPath(cabinetLevel == 1 ? "/Attendant" : "/Operator");
        }

        private void EndCabinetLogin()
        {
            int token = cabinetActiveToken != 0 ? cabinetActiveToken : cabinetLoginNonce;
            cabinetLoginNonce = cabinetActiveToken = cabinetLevel = 0;
            cabinetDigits = "";
            if (token == 0) return;
            var logout = new Hal.SBoxPacket(20004,1,2,3);
            logout.data[1] = 1;
            logout.data[2] = token;
            Hal.SBoxIOStream.Write(logout);
        }

        private void TickCabinetLogin()
        {
            if (cabinetLevel != 0 && !CabinetPathAllowed(cabinetPath)) CloseCabinetMenu();
            else if (cabinetLoginNonce != 0 && Time.realtimeSinceStartup >= cabinetLoginDeadline)
            { EndCabinetLogin(); CabinetLoginFailed("Board did not confirm login"); }
        }

        private void CabinetInputPacket(Hal.SBoxPacket packet)
        {
            BallySboxProbe40001Received(packet);
            if (packet.source != 4 || packet.target != 1 || packet.data == null || packet.data.Length < 14) return;
            cabinetInputLow = packet.data[10];
            cabinetInputHigh = packet.data[11];
            cabinetPrinterState = packet.data[5];
            cabinetBillState = packet.data[6];
            cabinetInputTime = Time.unscaledTime;
            if (!useBoardSession) BallySboxBackendMarkDataChanged();
            bool down = (packet.data[10] & (1 << 5)) != 0;
            if (down && !cabinetSetHeld) ReceiveCabinetSet("");
            cabinetSetHeld = down;
        }
#endif

        private void CloseCabinetMenu()
        {
            if (!CabinetMenuActive) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            CancelPageRead();
#endif
            BallyOnCabinetMenuClosing();
            BallyAppendEvent("Attendant Menu Exited", "");
            RestoreBallyForeignOverlay();
#if UNITY_ANDROID && !UNITY_EDITOR
            EndCabinetLogin();
#endif
            RemoveCabinetScreen();
            cabinetPath = null;
            if (portraitCanvas != null)
                portraitCanvas.GetComponent<GraphicRaycaster>().enabled = cabinetPreviousMainRaycaster;
#if UNITY_ANDROID && !UNITY_EDITOR
            cabinetMeterWords = null;
            meterQueryPending = false;
            localGameAccounting = null;
            localAccountingPending = false;
#endif
            foreach (var caster in cabinetPausedRaycasters) if (caster != null) caster.enabled = true;
            cabinetPausedRaycasters.Clear();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        private void CabinetBack()
        {
            if (cabinetPath == "") CloseCabinetMenu();
            else OpenCabinetPath(MenuParent(cabinetPath));
        }

        private void OpenCabinetPath(string path)
        {
            if (!useBoardSession && UseBallyAlpha2Menu && path == "/History/Game Play History")
            {
                OpenBallyGameHistory();
                return;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (path != "" && !CabinetPathAllowed(path)) return;
            if (path == "" && !UseBallyAlpha2Menu) EndCabinetLogin();
#endif
            foreach (string key in cabinetMore.Keys.ToArray())
                if (path != key && !path.StartsWith(key+"/", StringComparison.Ordinal)) cabinetMore.Remove(key);
#if UNITY_ANDROID && !UNITY_EDITOR
            CancelPageRead();
#endif
            cabinetPath = path;
            cabinetPage = 0;
            cabinetMixer = false;
            cabinetRefreshAt = 0;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (UseBallyAlpha2Menu && useBoardSession && cabinetLevel > 0 && !string.IsNullOrEmpty(path))
                EnterPageRead(path);
#endif
            DrawCabinetPage();
        }

        private Texture2D CabinetTexture(string key) { return Resources.Load<Texture2D>(CabinetResource+key); }

        private Button CabinetButton(Rect bounds, string caption, string image, Action action)
        {
            string key = String.IsNullOrEmpty(image) ? "gold-120x60" : image;
            Texture2D[] frames;
            if (!cabinetFrames.TryGetValue(key,out frames))
            {
                frames = Enumerable.Range(0,4).Select(i=>CabinetTexture(key+"-"+i)).ToArray();
                cabinetFrames.Add(key,frames);
            }
            var button = UiButton(cabinetScreen,bounds,() => {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (!CabinetMenuActive || (cabinetPath != "" && !CabinetPathAllowed(cabinetPath))) return;
#endif
                action();
            },frames[0]);
            button.gameObject.AddComponent<RouletteOriginalButtonFrames>().Configure(button,frames);
            button.name = caption.Replace('\n',' ');
            string[] lines = caption.Split('\n');
            float height = cabinetFont.Height;
            for (int i=0;i<lines.Length;i++)
            {
                var area = new Rect(9,(bounds.height-lines.Length*height)/2f+height*i,bounds.width-18,height);
                new PictureLabel((RectTransform)button.transform,area,cabinetFont,nativeSize:true).Set(lines[i]);
            }
            return button;
        }

        private void DrawCabinetPage()
        {
            if (cabinetScreen != null) RemoveCabinetScreen();
            Rect screen = portraitRoot.rect;
            cabinetOverlay = UiRect(portraitRoot,new Rect(0,0,screen.width,screen.height),"Cabinet input shield");
            var shield = cabinetOverlay.gameObject.AddComponent<Image>();
            shield.color = UseBallyAlpha2Menu ? (Color)new Color32(137, 138, 134, 255) : Color.black;
            // OS366J SetScreenAttributes: AGKMEDIA=1, BottomCenter.
            float h = screen.height > screen.width ? Mathf.Floor(screen.height/2) : screen.height;
            cabinetScreen = UiRect(cabinetOverlay,new Rect(0,screen.height-h,screen.width,h),"Cabinet operator menu");
            // 不添加 RectMask2D：实测会裁掉全部子节点（背景 RawImage 在自身节点不受影响，
            // 按钮是子节点全被裁掉，只剩紫粉底色）。菜单内容布局已限制在 1080x960 区域内，
            // 不依赖遮罩裁剪。若未来需要裁剪，先确认 RectTransform 已完成布局再挂。
            var background = cabinetScreen.gameObject.AddComponent<RawImage>();
            background.texture = CabinetTexture(cabinetPath.StartsWith("/Attendant",StringComparison.Ordinal)
                ? "dk-blue-black-gradient" : "dk-purple-black-gradient");
            if (UseBallyAlpha2Menu)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (cabinetPath == "" && cabinetLevel == 0) { DrawCabinetLogin(); return; }
#endif
                HideBallyForeignOverlay();
                DrawBallyPage(h);
#if UNITY_ANDROID && !UNITY_EDITOR
                if (!pageDetails && pageShown != null && ballyConfirm != "clearPeriod")
                    CardButton(140,h,"Card\nDetails",() => {
                        if (pageShown == null) return;
                        pageDetails=true;
                        detailPage=0;
                        DrawCabinetPage();
                    });
#endif
                return;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (cabinetPath == "") { DrawCabinetLogin(); return; }
#endif
            int pages = 1;
            bool navigation = cabinetNodes.Values.Any(n=>MenuParent(n.path)==cabinetPath);
            if (navigation)
            {
                DrawCabinetColumns();
                if (cabinetPath == "/Attendant" || cabinetPath == "/Operator")
                {
                    var status = UiText(cabinetScreen, new Rect(screen.width-310, 10, 300, 50),
                        "Pending Status:\n" + cabinetPath.Substring(1) + " Menu Entered", 16, Color.white);
                    status.alignment = TextAnchor.UpperRight;
                    status.raycastTarget = false;
                }
            }
            else if (cabinetReports.ContainsKey(cabinetPath))
            {
                var report = cabinetReports[cabinetPath];
                pages = report.pages.Length;
                DrawCabinetReport(report.pages[cabinetPage]);
            }
            else if (cabinetPath.EndsWith("/Help",StringComparison.Ordinal))
            {
                var topic = helpPages[cabinetPage];
                // HtmlHelp/MessageWindow.xml defines the content window.
                var sheet = UiImage(cabinetScreen,new Rect(280,168,800,500),
                    CabinetTexture("help-"+topic.id),topic.id);
                foreach (var link in topic.links)
                {
                    var hotspot = UiButton(sheet.rectTransform,new Rect(link.x,link.y,link.w,link.h),() => {
                        int target = Array.FindIndex(helpPages,t=>t.id==link.target);
                        if (target >= 0) { cabinetPage=target; DrawCabinetPage(); }
                    });
                    hotspot.name = link.image;
                }
            }
            else if (cabinetPath.EndsWith("/SoundTests") || cabinetPath.EndsWith("/Setup/Volume"))
            {
                DrawCabinetAudio();
            }
            else if (cabinetPath.EndsWith("/VideoTests"))
            {
                Color[] colors = { Color.white, Color.red, Color.green, Color.blue, Color.black };
                pages = colors.Length;
                var patch = UiImage(cabinetScreen,new Rect(0,0,cabinetScreen.rect.width,h-70),Texture2D.whiteTexture,"Video test pattern");
                patch.color = colors[cabinetPage];
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            else if (cabinetPath.EndsWith("/TouchScreen/TouchScreen1", StringComparison.Ordinal) ||
                cabinetPath.EndsWith("/TouchScreen/TouchScreen3", StringComparison.Ordinal))
            {
                DrawCabinetTouchTest(cabinetPath.EndsWith("TouchScreen3", StringComparison.Ordinal));
            }
#endif
            else
            {
                DrawCabinetValuePage();
            }
            if (pages > 1)
            {
                if (cabinetPage > 0) CabinetButton(new Rect(cabinetScreen.rect.width-265,h-65,120,60),"Previous","blue-panel",() => { cabinetPage--; DrawCabinetPage(); });
                UiText(cabinetScreen,new Rect(cabinetScreen.rect.width-320,h-65,55,60),(cabinetPage+1)+" / "+pages,16,Color.white);
                if (cabinetPage+1 < pages) CabinetButton(new Rect(cabinetScreen.rect.width-135,h-65,120,60),"Next","blue-panel",() => { cabinetPage++; DrawCabinetPage(); });
            }
            if (!navigation) CabinetButton(new Rect(130,h-65,120,60),"Back","lt-purple-120x60",CabinetBack);
            CabinetButton(new Rect(5,h-65,120,60),"Return\nTo Game","gold-120x60",CloseCabinetMenu);
        }

        private void DrawCabinetColumns()
        {
            string[] levels = cabinetPath.Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries);
            string parent = levels.Length == 0 ? "" : "/"+levels[0];
            int column = 0;
            int capacity = Mathf.FloorToInt((cabinetScreen.rect.height-61)/60)+1;
            for (int depth=1; ; depth++)
            {
                var nodes = cabinetNodes.Values.Where(n=>MenuParent(n.path)==parent).ToList();
                string branch = parent;
                int expanded;
                cabinetMore.TryGetValue(branch,out expanded);
                for (int group=0; group<=expanded; group++,column++)
                {
                    float x = 5+120*column;
                    foreach (var item in nodes.Skip(group*capacity).Take(capacity).Select((node,row)=>new {node,row}))
                    {
                        var node = item.node;
                        string target = node.path;
                        if (IsBallyNoopPath(target))
                            CabinetButton(new Rect(x,1+60*item.row,120,60),node.title,node.image,()=>{});
                        else
                            CabinetButton(new Rect(x,1+60*item.row,120,60),node.title,node.image,()=>OpenCabinetPath(target));
                    }
                    if ((group+1)*capacity<nodes.Count)
                    {
                        int next=group+1;
                        CabinetButton(new Rect(x,1+60*capacity,120,60),"More","gold-120x60",()=>{
                            cabinetMore[branch]=next;
                            OpenCabinetPath(branch);
                        });
                    }
                }
                if (depth>=levels.Length) break;
                parent += "/"+levels[depth];
            }
        }

        private void RemoveCabinetScreen()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EndCabinetTouchTest();
#endif
            cabinetLiveText = null;
            cabinetDataStatus = null;
            cabinetCashoutControl = null;
            cabinetReportFields.Clear();
            cabinetOverlay.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(cabinetOverlay.gameObject);
            else DestroyImmediate(cabinetOverlay.gameObject);
            cabinetOverlay = cabinetScreen = null;
        }

        private void DrawCabinetReport(MenuPage page)
        {
            float pageWidth = cabinetScreen.rect.width;
            foreach (var part in page.parts)
            {
                bool value = part.type != "label";
                string caption;
                if (value) caption = "";
                else if (!cabinetStrings.TryGetValue(part.key,out caption)) caption = part.key.Replace('_',' ');
                bool right = part.align == "right";
                float x = part.x;
                float width = right ? x : pageWidth-x;
                float height = part.type == "list" ? 155 : 16;
                var label = UiText(cabinetScreen,new Rect(right ? x-width : x,part.y,width,height),caption,14,Color.white);
                label.alignment = right ? TextAnchor.UpperRight : TextAnchor.UpperLeft;
                if (value) cabinetReportFields.Add(label,part);
            }
            if (cabinetReportFields.Count != 0) DrawCabinetDataStatus();
        }

        private void DrawCabinetValuePage()
        {
            MenuNode node = cabinetNodes[cabinetPath];
            string title = string.IsNullOrWhiteSpace(node.title) ?
                MenuParent(node.path).Split('/').Last() : node.title;
            float width = cabinetScreen.rect.width - 100;
            UiText(cabinetScreen,new Rect(50,27,width,59),title.Replace('\n',' '),32,Color.white)
                .alignment = TextAnchor.MiddleLeft;
            cabinetPagePreview = CabinetPreviewBody(cabinetPath);
            cabinetLiveText = UiText(cabinetScreen,new Rect(50,114,width,300),"",22,Color.white);
            cabinetLiveText.alignment = TextAnchor.UpperLeft;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (cabinetPath.EndsWith("/Commands/Cashout", StringComparison.Ordinal))
                cabinetCashoutControl = CabinetButton(new Rect(50,430,120,60),"Cashout","green-120x60",() => {
                    if (CabinetPageValue() == null || !board.CanSend || cabinetIntent != null) return;
                    // Continue through the normal iDeck confirmation and board receipt.
                    CloseCabinetMenu();
                    BoardDeckReleased(ideckCashoutButton);
                });
#endif
            DrawCabinetDataStatus();
        }

        private void DrawCabinetDataStatus()
        {
            Rect page = cabinetScreen.rect;
            cabinetDataStatus = UiText(cabinetScreen,
                new Rect(20,page.height - 108,page.width - 40,34),"",21,Color.white);
            RefreshCabinetData();
        }

        private void RefreshCabinetData()
        {
            bool demo;
            if (cabinetReportFields.Count > 0)
            {
                demo = true;
                foreach (var pair in cabinetReportFields)
                {
                    string value = null;
#if UNITY_ANDROID && !UNITY_EDITOR
                    value = CabinetReportValue(pair.Value.key);
#endif
                    pair.Key.text = value ?? "—";
                    demo &= value == null;
                }
                foreach (var pair in cabinetReportFields)
                {
                    if (demo) pair.Key.text = CabinetReportSample(pair.Value);
                    pair.Key.color = demo ? CabinetPreviewColor : Color.white;
                }
            }
            else
            {
                string value = CabinetPageValue();
                demo = value == null;
                cabinetLiveText.text = value ?? cabinetPagePreview;
                cabinetLiveText.color = demo ? CabinetPreviewColor : Color.white;
#if UNITY_ANDROID && !UNITY_EDITOR
                if (cabinetCashoutControl != null)
                    cabinetCashoutControl.interactable = !demo && board.CanSend && cabinetIntent == null;
#endif
            }
            cabinetDataStatus.text = demo ? "DEMO DATA  /  PREVIEW ONLY" : "Live data  /  — unavailable";
            cabinetDataStatus.color = demo ? CabinetPreviewColor : Color.white;
        }

        private void DrawCabinetAudio()
        {
            var sound = Resources.Load<AudioClip>(CabinetResource+"test-sound");
            if (cabinetPath.EndsWith("/Setup/Volume"))
            {
                if (cabinetMixer)
                    UiText(cabinetScreen,new Rect(50,80,700,150),"Game Volume     10\n\nExternal Volume     1",20,Color.white);
                else
                {
                    int level = CabinetVolumeLevel();
                    var value = UiText(cabinetScreen,new Rect(100,30,600,60),"Master Volume    "+level,20,Color.white);
                    var track = UiImage(cabinetScreen,new Rect(370,100,60,220),CabinetTexture("gray-black-gradient"),"Master volume");
                    track.raycastTarget = true;
                    var handle = UiImage(track.rectTransform,new Rect(0,0,60,22),CabinetTexture("gold-120x60-0"),"Fader");
                    var slider = track.gameObject.AddComponent<Slider>();
                    slider.direction = Slider.Direction.BottomToTop;
                    slider.handleRect = handle.rectTransform;
                    slider.minValue = 1;
                    slider.maxValue = 10;
                    slider.wholeNumbers = true;
                    slider.value = level;
                    slider.onValueChanged.AddListener(v => {
                        cabinetMasterVolume = Mathf.RoundToInt(v);
                        PlayerPrefs.SetInt("CabinetMasterVolume",cabinetMasterVolume);
                        PlayerPrefs.Save();
                        ApplyPcPlayerVolume();
                        value.text = "Master Volume    "+cabinetMasterVolume;
                    });
                }
                CabinetButton(new Rect(410,400,120,60),cabinetMixer ? "Master Volume" : "Mixer Settings","lt-purple-120x60",
                    () => { cabinetMixer = !cabinetMixer; DrawCabinetPage(); });
            }
            CabinetButton(new Rect(250,400,120,60),"Play Test Sound","green-120x60",() => {
                if (sound != null && audioSource != null) audioSource.PlayOneShot(sound);
            });
        }

        private int CabinetVolumeLevel()
        {
            if (cabinetMasterVolume < 0) cabinetMasterVolume = Mathf.Clamp(PlayerPrefs.GetInt("CabinetMasterVolume",10),1,10);
            return cabinetMasterVolume;
        }

        // MISCO positions from OS366J agk/cfg/volumes.cfg, at 0.5 dB per position.
        private static readonly int[] CabinetFaderPositions = {107,115,122,128,133,138,142,146,149,152};
        private float CabinetVolumeGain()
        {
            return Mathf.Pow(10f,(CabinetFaderPositions[CabinetVolumeLevel()-1]-152)*.5f/20f);
        }

        private string CabinetPageValue()
        {
            if (cabinetPath.EndsWith("/PVI") || cabinetPath.EndsWith("/VLTInfo") || cabinetPath.EndsWith("/GameSetup/Info"))
                return Application.productName+"    "+Application.version+"\n\nUnity    "+Application.unityVersion+
                    "\n\n"+SystemInfo.deviceModel+"\n"+SystemInfo.operatingSystem;
            if (cabinetPath.EndsWith("/Setup/RTC")) return DateTime.Now.ToString("yyyy-MM-dd    HH:mm:ss");
#if UNITY_ANDROID && !UNITY_EDITOR
            bool valid = boardOnline && board != null && board.State != null && board.State.Ready && board.State.Status == 0;
            if (cabinetPath.EndsWith("/Accounting/Game"))
                return valid ? LocalGameAccounting(board.State) : null;
            if (cabinetPath.EndsWith("/HistoryDisplay/Current"))
                return valid ? LocalRoundHistory(board.State) : null;
            if (cabinetPath.EndsWith("/Commands/Cashout"))
            {
                if (!valid) return null;
                using (var activity = CabinetActivity())
                    return activity.Call<bool>("hasCabinetOwner") ?
                        "Credit (units)    "+board.State.Credit+"\n\nConfirm the cashout on the iDeck." : null;
            }
            if (cabinetPath.Contains("/Peripheral/InputOutput/") || cabinetPath.EndsWith("/ComPortDisplay"))
                return Time.unscaledTime-cabinetInputTime > 1f ? null :
                    "Inputs    "+((uint)cabinetInputHigh).ToString("X8")+" "+((uint)cabinetInputLow).ToString("X8")+
                    "\n\nPrinter status    "+cabinetPrinterState+"\n\nBill acceptor status    "+cabinetBillState;
#endif
            return null;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static readonly Vector2[] CabinetTouchTargets = {
            new Vector2(.5f, .5f), new Vector2(.12f, .16f), new Vector2(.88f, .16f),
            new Vector2(.88f, .84f), new Vector2(.12f, .84f)
        };
        private RectTransform cabinetTouchSurface;
        private RectTransform cabinetTouchDeckOverlay;
        private RawImage cabinetTouchTarget;
        private Text cabinetTouchStatus;
        private bool cabinetTestingDeckTouch;
        private int cabinetTouchStep;

        private void DrawCabinetTouchTest(bool deck)
        {
            if (deck && (!ideckSecondDisplay || !ideckCanvas || !ideckCanvas.enabled))
            {
                DrawCabinetValuePage();
                return;
            }
            cabinetTouchStatus = UiText(cabinetScreen, new Rect(30, 18, cabinetScreen.rect.width - 60, 60),
                deck ? "iDeck touch verification" : "Main touch verification", 28, Color.white);
            cabinetTestingDeckTouch = deck;

            var canvas = deck ? (RectTransform)ideckCanvas.transform : cabinetScreen;
            Rect bounds = deck ? new Rect(0, 0, canvas.rect.width, canvas.rect.height)
                : new Rect(32, 85, canvas.rect.width - 64, canvas.rect.height - 165);
            var surface = UiImage(canvas, bounds, Texture2D.whiteTexture, "Touch verification");
            surface.color = new Color(.06f, .08f, .1f, 1);
            cabinetTouchSurface = surface.rectTransform;
            cabinetTouchStep = 0;
            cabinetTouchTarget = UiImage(cabinetTouchSurface, new Rect(0, 0, 32, 32),
                Texture2D.whiteTexture, "Touch target");
            cabinetTouchTarget.color = Color.yellow;
            if (deck) cabinetTouchDeckOverlay = cabinetTouchSurface;
            else
            {
                surface.raycastTarget = true;
                var trigger = surface.gameObject.AddComponent<EventTrigger>();
                var down = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
                down.callback.AddListener(e => {
                    var pointer = (PointerEventData)e;
                    Vector2 local;
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(cabinetTouchSurface,
                        pointer.position, pointer.pressEventCamera, out local))
                        SampleCabinetTouch(local.x / bounds.width, -local.y / bounds.height);
                });
                trigger.triggers.Add(down);
            }
            MoveCabinetTouchTarget();
        }

        private void MoveCabinetTouchTarget()
        {
            bool done = cabinetTouchStep == CabinetTouchTargets.Length;
            cabinetTouchTarget.gameObject.SetActive(!done);
            if (done)
            {
                cabinetTouchStatus.text = "Touch check passed (5/5)";
                return;
            }
            Vector2 target = CabinetTouchTargets[cabinetTouchStep];
            Rect area = cabinetTouchSurface.rect;
            cabinetTouchTarget.rectTransform.anchoredPosition =
                new Vector2(target.x * area.width - 16, 16 - target.y * area.height);
            cabinetTouchStatus.text = "Touch the yellow target (" + (cabinetTouchStep + 1) + "/5)";
        }

        private void SampleCabinetTouch(float x, float y)
        {
            if (!cabinetTouchSurface || cabinetTouchStep >= CabinetTouchTargets.Length) return;
            Vector2 target = CabinetTouchTargets[cabinetTouchStep];
            if (Mathf.Abs(x - target.x) > .06f || Mathf.Abs(y - target.y) > .06f)
            {
                cabinetTouchStatus.text = "Touch outside target. Try again (" + (cabinetTouchStep + 1) + "/5)";
                return;
            }
            cabinetTouchStep++;
            MoveCabinetTouchTarget();
        }

        private void EndCabinetTouchTest()
        {
            if (cabinetTouchDeckOverlay)
            {
                cabinetTouchDeckOverlay.gameObject.SetActive(false);
                Destroy(cabinetTouchDeckOverlay.gameObject);
            }
            cabinetTouchDeckOverlay = null;
            cabinetTouchSurface = null;
            cabinetTouchTarget = null;
            cabinetTouchStatus = null;
            cabinetTestingDeckTouch = false;
        }

        private static string LocalRoundHistory(SBoxApi.SBoxRouletteState state)
        {
            if (state.Rounds == 0 || state.Pocket < 0 || state.Wager == 0)
                return "No roulette round data available";
            bool awaitingPayment = state.Phase == SBoxApi.SBoxRoulettePhase.Result ||
                state.Phase == SBoxApi.SBoxRoulettePhase.Double;
            return "Round    " + state.Rounds + "\nWinning number    " + state.Pocket +
                "\nWager    " + state.Wager + " credits" +
                "\nBase return    " + state.BaseReturn + " credits" +
                (awaitingPayment ? "\nPending return    " + state.UnpaidWin :
                    "\nFinal return    " + state.FinalReturn) + " credits" +
                "\nDouble rounds    " + state.DoubleRounds;
        }
#endif

        private bool ServiceCabinetMenu()
        {
#if UNITY_EDITOR
            if (Input.GetKey(KeyCode.LeftControl) && Input.GetKey(KeyCode.LeftShift) && Input.GetKeyDown(KeyCode.M))
            { ReceiveCabinetSet(""); return true; }
#endif
            if (!CabinetMenuActive) return false;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!useBoardSession)
            {
                ServiceCabinetMeters();
                ServiceLocalGameAccounting();
            }
#endif
            if (Input.GetKeyDown(KeyCode.Escape)) CabinetBack();
            if (cabinetDataStatus != null && Time.unscaledTime >= cabinetRefreshAt)
            {
                cabinetRefreshAt = Time.unscaledTime + .5f;
                RefreshCabinetData();
            }
            return true;
        }
    }
}
