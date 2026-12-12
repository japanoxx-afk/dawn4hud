// Dawn of War 4: 자원창(좌상단)을 부대 HUD 위로 옮기는 화면 표시 전용 플러그인.
// 게임 로직/네트워크는 건드리지 않고, UI RectTransform 의 위치만 매 프레임 맞춥니다.
// Unity 6.3(metadata v39)은 BepInEx 의 interop 자동 생성이 실패하므로, GameAssembly.dll 의 il2cpp_* API 를 직접 호출합니다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Preloader.Core.Patching;
using System.Threading;
using BepInEx.Unity.IL2CPP.Hook;

namespace DoW4ResourceBarMover
{
    // BepInEx 의 플러그인 로더는 Unity 6.3 에서 동작하지 않으므로 '프리로더 패처'로 로드하고,
    // 게임이 초기화된 뒤 별도 스레드에서 프레임 훅을 설치합니다.
    [PatcherPluginInfo("seo.dow4.resourcebarmover", "DoW4 ResourceBar Mover", "1.0.0")]
    public class Plugin : BasePatcher
    {
        internal static ManualLogSource L;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> TargetPath, AnchorPath, ReparentPath;
        internal static ConfigEntry<float> OffsetX, OffsetY;
        internal static ConfigEntry<bool> DumpOnStart;
        internal static ConfigEntry<bool> GridEnabled;
        internal static ConfigEntry<int> GridColumns;
        internal static ConfigEntry<float> GridRowGap, GridShiftX;
        internal static ConfigEntry<bool> SideEnabled, BuildKeyPriority, AutoCollapse;
        internal static ConfigEntry<string> SidePath;
        internal static ConfigEntry<float> SideGap;
        internal static ConfigFile Cfg;

        public override void Initialize()
        {
            L = Log;
            Cfg = Config;
            Enabled = Config.Bind("Move", "Enabled", true, "자원창 이동 사용");
            TargetPath = Config.Bind("Move", "TargetPath", "", "옮길 UI 오브젝트 경로(GameObject.Find 형식)");
            AnchorPath = Config.Bind("Move", "AnchorPath", "", "기준이 될 부대 HUD 오브젝트 경로. 자원창의 왼쪽 아래 모서리를 이 오브젝트의 왼쪽 위 모서리에 맞춤");
            ReparentPath = Config.Bind("Move", "ReparentPath", "WindowContainer/InGameHud/InGameHud", "자원창을 이 오브젝트 밑으로 옮김(원래 부모의 표시 영역에 잘려 안 보이는 것 방지). 비우면 옮기지 않음");
            OffsetX = Config.Bind("Move", "OffsetX", 0f, "기준 위치에서 오른쪽(+)으로 밀 픽셀");
            OffsetY = Config.Bind("Move", "OffsetY", 6f, "기준 위치에서 위(+)로 밀 픽셀");
            DumpOnStart = Config.Bind("Debug", "ClassDump", true, "시작할 때 관련 클래스 목록을 class_dump.txt 에 기록");
            GridEnabled = Config.Bind("Grid", "Enabled", true, "부대창 칸을 여러 줄로 배치");
            GridColumns = Config.Bind("Grid", "Columns", 10, "한 줄에 놓을 칸 수");
            GridRowGap = Config.Bind("Grid", "RowGap", 4f, "줄 사이 간격(픽셀)");
            GridShiftX = Config.Bind("Grid", "ShiftX", -80f, "부대창 전체를 가로로 이동(1440p 기준 픽셀, -왼쪽)");
            SideEnabled = Config.Bind("Side", "Enabled", true, "유닛/건물 정보창을 부대창 오른쪽 옆에 표시");
            SidePath = Config.Bind("Side", "Path", "WindowContainer/InGameHud/InGameHud/EntityContextMenu", "정보창 오브젝트 경로");
            AutoCollapse = Config.Bind("Keys", "AutoCollapseBuildMenu", true, "일꾼 건설 메뉴를 배치/취소 후 자동으로 접음");
            BuildKeyPriority = Config.Bind("Keys", "BuildMenuPriority", true, "B 건설 메뉴가 열려 있을 때 건설 단축키와 겹치는 유닛 명령 단축키를 잠시 끔");
            SideGap = Config.Bind("Side", "Gap", 8f, "부대창과 정보창 사이 간격(픽셀)");
            var th = new Thread(Boot) { IsBackground = true, Name = "ResourceBarMover" };
            th.Start();
        }

        static void Boot()
        {
            try
            {
                // 게임 창이 뜨고 il2cpp 가 초기화될 때까지 대기
                var proc = System.Diagnostics.Process.GetCurrentProcess();
                for (int i = 0; i < 600; i++) { proc.Refresh(); if (proc.MainWindowHandle != IntPtr.Zero) break; Thread.Sleep(500); }
                Thread.Sleep(8000);
                for (int i = 0; i < 120 && !Il2Cpp.Ready(); i++) Thread.Sleep(1000);
                Il2Cpp.Init();
                if (DumpOnStart.Value) Il2Cpp.DumpClasses(new[] { "ResourceBar", "SquadBar", "UnitBar", "Hud", "HUD", "Reserve" });
                try { BuildMenuApi.Scan(); } catch (Exception e) { L.LogWarning("건설 메뉴 클래스 검색 실패: " + e.Message); }
                FrameHook.Install();
                L.LogInfo("ResourceBarMover 준비 완료. 게임 중 Ctrl+F10 을 누르면 UI 구조를 BepInEx\\ui_dump.txt 에 저장합니다.");
            }
            catch (Exception e) { L.LogError("초기화 실패: " + e); }
        }
    }
    static unsafe class FrameHook
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void StaticVoid(IntPtr methodInfo);
        static StaticVoid _hook, _orig;
        static INativeDetour _detour;
        static int _frame;
        static bool _dumpHeld;

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        public static void Install()
        {
            var canvas = Il2Cpp.Class("UnityEngine", "Canvas");
            var m = Il2Cpp.Method(canvas, "SendWillRenderCanvases", 0);
            if (m == IntPtr.Zero) throw new Exception("Canvas.SendWillRenderCanvases 없음");
            var ptr = *(IntPtr*)m; // MethodInfo.methodPointer
            _hook = OnFrame;
            _detour = INativeDetour.CreateAndApply(ptr, _hook, out _orig);
            Plugin.L.LogInfo($"프레임 훅 설치: 0x{ptr.ToInt64():X}");
        }

        static readonly Dictionary<string, int> _errAt = new();
        // 기능별 처리 시간 측정: 10초마다 오래 걸린 기능을 로그에 남김(프레임 드랍 원인 찾기용)
        static readonly Dictionary<string, (double sum, double max)> _perf = new();
        static readonly System.Diagnostics.Stopwatch _sw = new();
        static void Safe(string what, Action a)
        {
            _sw.Restart();
            try { SafeInner(what, a); }
            finally
            {
                double ms = _sw.Elapsed.TotalMilliseconds;
                _perf.TryGetValue(what, out var v); _perf[what] = (v.sum + ms, Math.Max(v.max, ms));
            }
        }
        static void PerfReport()
        {
            if (_frame % 600 != 0) return;
            var bad = new List<string>();
            foreach (var kv in _perf) if (kv.Value.max > 4 || kv.Value.sum / 600 > 0.5) bad.Add($"{kv.Key} 평균 {kv.Value.sum / 600:0.00}ms 최대 {kv.Value.max:0.0}ms");
            if (bad.Count > 0) Plugin.L.LogWarning("성능: " + string.Join(", ", bad));
            _perf.Clear();
        }
        static void SafeInner(string what, Action a)
        {
            try { a(); }
            catch (Exception e)
            {
                if (!_errAt.TryGetValue(what, out var last) || _frame - last > 600) { _errAt[what] = _frame; Plugin.L.LogError($"{what} 처리 오류: {e.Message}"); }
                if (what == "부대창") Grid.Reset(); else if (what == "정보창") SidePanel.Reset();
            }
        }

        // Pre: 게임의 UI 갱신(레이아웃·마스크 잘림 영역 계산) 전에 한 번 배치 -> 잘림 영역이 새 위치 기준으로 계산돼 아이콘 잘림·깜빡임 방지
        // 그 뒤 원래 갱신, 이어서 한 번 더 배치(레이아웃이 되돌린 것만 다시 맞춤)
        internal static bool Pre;
        static void OnFrame(IntPtr mi)
        {
            if (_frame > 0)
            {
                Pre = true;
                try
                {
                    Safe("부대창", () => Grid.Tick(_frame));
                    Safe("정보창", () => SidePanel.Tick(_frame));
                    if (Plugin.Enabled.Value) Safe("자원창", () => Mover.Tick(_frame));
                }
                catch { }
                finally { Pre = false; }
            }
            _orig(mi);
            try
            {
                _frame++;
                bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0, f10 = (GetAsyncKeyState(0x79) & 0x8000) != 0;
                if (ctrl && f10) { if (!_dumpHeld) { _dumpHeld = true; UiDump.Run(); } } else _dumpHeld = false;
                if (_frame % 120 == 0) Mover.ReloadIfChanged();
                // 한 기능이 실패해도 나머지는 계속 동작하도록 따로 처리
                Safe("부대창", () => Grid.Tick(_frame));
                Safe("정보창", () => SidePanel.Tick(_frame));
                if (Plugin.Enabled.Value) Safe("자원창", () => Mover.Tick(_frame));
                Safe("건설키", () => BuildKeys.Tick(_frame));
                Safe("메뉴접기", () => BuildMenuAuto.Tick(_frame));
            Safe("워기어키", () => WargearKeys.Tick(_frame));
            Safe("매치유형", () => MatchTypes.Tick(_frame));
                // 게임 레이아웃이 창을 원래 자리로 되돌린 상태로 마스크 잘림(Cull)을 계산해 두므로, 우리가 다시 옮긴 뒤 잘림을 한 번 더 계산(마우스오버 때 내용이 사라지는 깜빡임 방지)
                Safe("잘림", () => U.Recull());
                Diag.Report(_frame);
                PerfReport();
            }
            catch (Exception e)
            {
                if (_frame % 600 == 1) Plugin.L.LogError("프레임 처리 오류: " + e.Message);
            }
        }
    }

    // 자원창 이동
    // 대전(리플레이 포함) 화면인지 가볍게 확인. 리플레이 플러그인은 부대창·정보창·자원창만 끄고 HUD 뿌리는 켜 두므로,
    // '창이 안 보임'을 '메뉴 화면'으로 착각해 무거운 전체 검색을 반복하지 않도록 함
    static unsafe class Hud
    {
        static IntPtr _box; static int _at = -1000; static bool _in;
        public static bool InBattle(int frame)
        {
            if (frame - _at < 15) return _in;
            _at = frame; _in = false;
            if (!U.Alive(_box) || !U.ActiveInHierarchy(_box)) _box = U.FindTransform("WindowContainer/InGameHud");
            if (_box == IntPtr.Zero) return false;
            int n = U.ChildCount(_box);
            for (int i = 0; i < n && !_in; i++) { var c = U.Child(_box, i); if (c != IntPtr.Zero && U.ActiveInHierarchy(c)) _in = true; }
            return _in;
        }
        // 창은 꺼져 있지만 그 창이 속한 진영 HUD 는 켜져 있음 = 잠시 숨긴 것(다시 찾을 필요 없음)
        public static bool Hidden(IntPtr part)
        {
            if (!U.Alive(part) || U.ActiveInHierarchy(part)) return false;
            IntPtr cur = part, parent = U.Parent(part); int guard = 0;
            while (parent != IntPtr.Zero && parent != _box && guard++ < 20) { cur = parent; parent = U.Parent(cur); }
            return parent != IntPtr.Zero && U.ActiveInHierarchy(cur);
        }
        public static bool Shown(IntPtr part) => U.Alive(part) && U.ActiveInHierarchy(part);
    }

    static unsafe class Mover
    {
        static IntPtr _target, _anchor;
        static bool _loggedMissing;

        internal static IntPtr _cT, _cA;      // 이름으로 찾은 대상(진영별 HUD 경로가 달라도 동작)
        static int _lastScan = -100000;

        public static void Tick(int frame)
        {
            if (frame % 30 == 0 && !FrameHook.Pre)
            {
                if (!Hud.InBattle(frame)) { _target = _anchor = IntPtr.Zero; _scanGap = 120; }
                else if (Hud.Hidden(_cA) || Hud.Hidden(_lastA)) { _target = _anchor = IntPtr.Zero; }
                else if (!(Hud.Shown(_target) && Hud.Shown(_anchor))) Locate(frame);
                if (_anchor != IntPtr.Zero) _lastA = _anchor;
            }
            if (_target == IntPtr.Zero || _anchor == IntPtr.Zero) return;
            if (!U.Alive(_target) || !U.Alive(_anchor)) { _target = _anchor = IntPtr.Zero; return; }
            if (!U.ActiveInHierarchy(_target) || !U.ActiveInHierarchy(_anchor)) return;
            if (frame % 30 == 0) EnsureParent();
            Place(frame);
        }
        static IntPtr _lastA; static int _scanGap = 120;

        static void Locate(int frame)
        {
                _target = FindTarget();
                _anchor = string.IsNullOrEmpty(Plugin.AnchorPath.Value) ? IntPtr.Zero : U.FindTransform(Plugin.AnchorPath.Value);
                if (_target == IntPtr.Zero && U.Alive(_cT) && U.ActiveInHierarchy(_cT)) _target = _cT;
                if (_anchor == IntPtr.Zero && U.Alive(_cA) && U.ActiveInHierarchy(_cA)) _anchor = _cA;
                if ((_target == IntPtr.Zero || _anchor == IntPtr.Zero) && frame - _lastScan >= _scanGap)
                {
                    _lastScan = frame;
                    ScanByName();
                    if (_target == IntPtr.Zero) _target = _cT;
                    if (_anchor == IntPtr.Zero) _anchor = _cA;
                    _scanGap = _target != IntPtr.Zero && _anchor != IntPtr.Zero ? 120 : Math.Min(3600, _scanGap * 2);   // 못 찾으면 점점 드물게
                }
                if (_target == IntPtr.Zero && !_loggedMissing && frame > 600) { _loggedMissing = true; Plugin.L.LogInfo("자원창 오브젝트를 아직 못 찾았습니다 (메뉴 화면이면 정상)."); }
        }

        static void Place(int frame)
        {
            var a = U.WorldCorners(_anchor);   // 0:좌하 1:좌상 2:우상 3:우하
            var t = U.WorldCorners(_target);
            if (a == null || t == null) return;
            float wantX = a[1].x + Plugin.OffsetX.Value, wantY = a[1].y + Plugin.OffsetY.Value;
            float dx = wantX - t[0].x, dy = wantY - t[0].y;
            SideBySide(wantX, wantY);
            if (Math.Abs(dx) < 0.5f && Math.Abs(dy) < 0.5f) return;
            var p = U.GetVec3(_target, "get_position");
            p.x += dx; p.y += dy;
            U.SetVec3(_target, "set_position", p);
            var t2 = U.WorldCorners(_target);
            Status(frame, $"이동 완료 left={t2[0].x:0} bottom={t2[0].y:0} right={t2[2].x:0} top={t2[2].y:0} parent={U.Name(U.Parent(_target))}");
        }

        // 오크: 자원 칸(ResourcesContainer)과 WAAAGH 막대(WaaaghContainer)가 위아래로 쌓여 있으므로 나란히 놓음
        static IntPtr _wTarget, _rc, _wc;
        static void SideBySide(float x, float y)
        {
            if (_wTarget != _target) { _wTarget = _target; _rc = U.FindChild(_target, "ResourcesContainer"); _wc = U.FindChild(_target, "WaaaghContainer"); }
            if (_rc == IntPtr.Zero || _wc == IntPtr.Zero || !U.ActiveInHierarchy(_rc) || !U.ActiveInHierarchy(_wc)) return;
            U.MoveTo(_rc, x, y);
            var r = U.WorldCorners(_rc);
            if (r == null) return;
            U.MoveTo(_wc, r[2].x + 6 * U.ScreenH() / 2156f, y);
        }

        // 경로로 못 찾을 때: 이름 구조(ResourceBar/Container/Resources, UnitBar/UIArt_UnitBarFrameContainer)로 찾기
        static void ScanByName()
        {
            var tp = Plugin.TargetPath.Value; var ap = Plugin.AnchorPath.Value;
            if (string.IsNullOrEmpty(tp) || string.IsNullOrEmpty(ap)) return;
            string[] tSeg = tp.Split('/'), aSeg = ap.Split('/');
            string tLeaf = tSeg[^1], tP1 = tSeg.Length > 1 ? tSeg[^2] : null, tP2 = tSeg.Length > 2 ? tSeg[^3] : null;
            string aLeaf = aSeg[^1], aP1 = aSeg.Length > 1 ? aSeg[^2] : null;
            var arr = U.FindAll("UnityEngine", "RectTransform");
            int n = Il2Cpp.ArrayLength(arr);
            IntPtr foundT = IntPtr.Zero, foundA = IntPtr.Zero;
            for (int i = 0; i < n && (foundT == IntPtr.Zero || foundA == IntPtr.Zero); i++)
            {
                var rt = Il2Cpp.ArrayGet(arr, i);
                if (rt == IntPtr.Zero) continue;
                var name = U.Name(rt);
                if (foundT == IntPtr.Zero && name == tLeaf)
                {
                    var p1 = U.Parent(rt);
                    if (tP1 == null || (p1 != IntPtr.Zero && U.Name(p1) == tP1 && (tP2 == null || U.Name(U.Parent(p1)) == tP2))) foundT = rt;
                    else if (rt == _cT) foundT = rt;
                }
                if (foundA == IntPtr.Zero && name == aLeaf)
                {
                    var p1 = U.Parent(rt);
                    if (aP1 == null || (p1 != IntPtr.Zero && U.Name(p1) == aP1)) foundA = rt;
                }
            }
            if (foundT != IntPtr.Zero && foundT != _cT) Plugin.L.LogInfo("자원창 찾음(이름 검색): " + U.PathOf(foundT));
            if (foundA != IntPtr.Zero && foundA != _cA) Plugin.L.LogInfo("부대창 찾음(이름 검색): " + U.PathOf(foundA));
            if (foundT != IntPtr.Zero) _cT = foundT;
            if (foundA != IntPtr.Zero) _cA = foundA;
        }
        static string _lastStatus;
        static int _lastStatusFrame;
        static void Status(int frame, string s)
        {
            bool sameKind = _lastStatus != null && s.Split(' ')[0] == _lastStatus.Split(' ')[0];
            if (sameKind && frame - _lastStatusFrame < 1800) return;
            _lastStatus = s; _lastStatusFrame = frame;
            Plugin.L.LogInfo("상태: " + s);
        }

        static void EnsureParent()
        {
            var rp = Plugin.ReparentPath.Value;
            if (string.IsNullOrEmpty(rp)) return;
            var np = U.FindTransform(rp);
            if (np == IntPtr.Zero) { var ub = U.Parent(_anchor); np = ub == IntPtr.Zero ? IntPtr.Zero : U.Parent(ub); rp = U.PathOf(np); }
            if (np == IntPtr.Zero || U.Parent(_target) == np) return;
            U.SetParent(_target, np);
            Plugin.L.LogInfo("자원창을 " + rp + " 밑으로 옮김");
        }

        static DateTime _cfgTime;
        internal static void ReloadIfChanged()
        {
            try
            {
                var tm = File.GetLastWriteTimeUtc(Plugin.Cfg.ConfigFilePath);
                if (_cfgTime == default) { _cfgTime = tm; return; }
                if (tm != _cfgTime) { _cfgTime = tm; Plugin.Cfg.Reload(); _loggedMissing = false; Plugin.L.LogInfo($"설정 다시 읽음: Target={Plugin.TargetPath.Value} Anchor={Plugin.AnchorPath.Value} Offset=({Plugin.OffsetX.Value},{Plugin.OffsetY.Value})"); }
            }
            catch { }
        }

        static IntPtr FindTarget()
        {
            var tp = Plugin.TargetPath.Value;
            if (string.IsNullOrEmpty(tp)) return IntPtr.Zero;
            var r = U.FindTransform(tp);
            if (r != IntPtr.Zero) return r;
            // 이미 부모를 옮긴 뒤에는 새 경로로 찾기
            var rp = Plugin.ReparentPath.Value;
            if (string.IsNullOrEmpty(rp)) return IntPtr.Zero;
            var leaf = tp.Substring(tp.LastIndexOf('/') + 1);
            return U.FindTransform(rp + "/" + leaf);
        }
    }

    // 부대창 칸을 N열 여러 줄로 배치 (카드 크기 유지, 부대창 테두리는 위로 늘림)
    static unsafe class Grid
    {
        const string ViewportRel = "ScrollViewContainer/UnitCardScrollView/Viewport";
        const string ScrollRel = "ScrollViewContainer/UnitCardScrollView";
        const string ToggleRel = "ScrollViewContainer/SMFD_BarContainer(FixedSlots)_Large/SMFD_Bar_Toggle";

        static IntPtr _frameObj, _bar, _viewport, _content, _scroll, _hbar, _build, _toggle;
        static bool _inited, _applied, _loggedMissing;
        static V3[] _frameOrig;                 // 원래 테두리 꼭짓점(월드)
        static float _padL, _padTop, _mL, _mB, _mR, _mT;   // 칸 여백, 테두리-칸영역 여백(월드 픽셀)
        static V3 _lastVc; static int _stable;
        internal static IntPtr Bar => U.Alive(_bar) ? _bar : IntPtr.Zero;
        internal static void Reset() { _frameObj = _bar = _viewport = IntPtr.Zero; _inited = false; _applied = false; _stable = 0; Active = false; _barHas = false; } internal static float FrameRight, FrameBottom, FrameTop; internal static bool Active;
        static V3 _buildOff, _toggleOff;        // 원래 테두리 오른쪽 위 기준 위치 차이
        static readonly List<IntPtr> _slots = new();
        static int _lastLogN = -1;

        static IntPtr FindFrame()
        {
            var ap = Plugin.AnchorPath.Value;
            var f = string.IsNullOrEmpty(ap) ? IntPtr.Zero : U.FindTransform(ap);
            if (f == IntPtr.Zero && U.Alive(Mover._cA) && U.ActiveInHierarchy(Mover._cA)) f = Mover._cA;
            return f;
        }

        public static void Tick(int frame)
        {
            if (!Plugin.GridEnabled.Value) { Active = false; if (_applied) Restore(); return; }
            if (frame % (_frameObj == IntPtr.Zero ? 10 : 30) == 0 && !FrameHook.Pre && !Hud.Shown(_frameObj) && !Hud.Hidden(_frameObj) && Hud.InBattle(frame))
            {
                var f = FindFrame();
                // ESC 메뉴 등으로 HUD가 잠시 꺼져 못 찾을 때는 기존 대상을 유지(다시 잡으면 이미 바뀐 크기를 원본으로 착각함)
                if (f != _frameObj && (f != IntPtr.Zero || !U.Alive(_frameObj))) { _frameObj = f; _inited = false; _applied = false; _bar = _viewport = IntPtr.Zero; _stable = 0; Active = false; _barHas = false; }
            }
            if (_frameObj == IntPtr.Zero) return;
            if (!U.Alive(_frameObj)) { _frameObj = IntPtr.Zero; return; }
            if (!U.ActiveInHierarchy(_frameObj)) { Active = false; return; }
            if (_bar == IntPtr.Zero || _viewport == IntPtr.Zero) { if (!FindParts()) return; }
            ShiftBar();
            if (!_inited)
            {
                // HUD 등장 애니메이션 중에는 위치/크기가 변하므로 0.5초 이상 멈춘 뒤 기준값을 잡음
                if (_bar == IntPtr.Zero || _viewport == IntPtr.Zero) { if (!FindParts()) return; }
                var v = U.WorldCorners(_viewport);
                if (v == null) return;
                bool same = Math.Abs(v[0].x - _lastVc.x) < 0.5f && Math.Abs(v[0].y - _lastVc.y) < 0.5f && Math.Abs(v[2].x - _lastVc.z) < 0.5f;
                _lastVc = new V3 { x = v[0].x, y = v[0].y, z = v[2].x };
                _stable = same ? _stable + (FrameHook.Pre ? 0 : 1) : 0;
                if (_stable < 30 || v[1].y < 0 || v[0].y < -(v[1].y - v[0].y) * 0.2f) return;
                if (!Init()) return;
            }

            CollectSlots();
            int cols = Math.Max(1, Plugin.GridColumns.Value);
            // 부대가 새로 생기거나 바뀌는 순간 빈 칸과 새 칸이 잠깐 같이 있어 20칸을 넘으면 3줄로 깨졌음: 넘치는 빈 칸은 빼고 배치
            for (int i = _slots.Count - 1; i >= 0 && _slots.Count > cols * 2; i--)
                if (_slotEmpty[i]) { _slots.RemoveAt(i); _slotEmpty.RemoveAt(i); }
            int n = _slots.Count;
            if (n == 0) return;
            int rows = (n + cols - 1) / cols;
            float gap = Plugin.GridRowGap.Value;

            var vc = U.WorldCorners(_viewport);
            var s0 = U.WorldCorners(_slots[0]);
            if (vc == null || s0 == null) return;
            // 새로 생긴 부대 칸은 작게 시작해 커지는 애니메이션이 있음: 가장 큰 칸 크기를 기준으로, 전체가 작아진 순간은 건너뜀
            float w = 0, h = 0;
            for (int i = 0; i < n; i++) { var ci = i == 0 ? s0 : U.WorldCorners(_slots[i]); if (ci == null) continue; w = Math.Max(w, ci[2].x - ci[0].x); h = Math.Max(h, ci[2].y - ci[0].y); }
            if (w < 2 || h < 2) return;
            if (w < _goodW * 0.8f || h < _goodH * 0.8f) return;
            _goodW = w; _goodH = h;
            float left = vc[0].x + _padL, top = vc[1].y - _padTop;

            for (int i = 0; i < n; i++)
            {
                int col = i % cols, row = i / cols;
                float wantX = left + col * w;
                float wantY = top - h + (rows - 1 - row) * (h + gap);
                var c = i == 0 ? s0 : U.WorldCorners(_slots[i]);
                if (c == null) continue;
                float dx = wantX - c[0].x, dy = wantY - c[0].y;
                if (Math.Abs(dx) < 0.3f && Math.Abs(dy) < 0.3f) continue;
                Diag.Hit("위치:부대칸"); var p = U.GetVec3(_slots[i], "get_position");
                p.x += dx; p.y += dy;
                U.SetVec3(_slots[i], "set_position", p);
            }

            FixGroupDecor();

            // 테두리: 칸 영역 기준(애니메이션 따라감), 폭은 N열에 맞추고 위로 늘림
            float extraH = (rows - 1) * (h + gap);
            float fLeft = vc[0].x - _mL, fBottom = vc[0].y - _mB;
            float newRight = vc[0].x + 2 * _padL + Math.Min(n, cols) * w + _mR;
            float newTop = vc[1].y + _mT + extraH;
            Resize(_frameObj, fLeft, fBottom, newRight - fLeft, newTop - fBottom);
            FrameRight = newRight; FrameBottom = fBottom; FrameTop = newTop; Active = true;

            PlaceAt(_build, newRight + _buildOff.x, newTop + _buildOff.y);
            PlaceAt(_toggle, newRight + _toggleOff.x, newTop + _toggleOff.y);
            _applied = true;
            if (n != _lastLogN) { _lastLogN = n; Plugin.L.LogInfo($"부대창 배치: {n}칸 -> {rows}줄 x {cols}열, 칸 {w:0.#}x{h:0.#}, 테두리 x={fLeft:0}..{newRight:0} y={fBottom:0}..{newTop:0}"); }
        }

        // 부대창 전체를 가로로 이동(미니맵 쪽). 게임이 위치를 다시 잡으면 그 값을 새 기준으로 삼음
        static V3 _barNative, _barLast; static bool _barHas;
        static void ShiftBar()
        {
            var p = U.GetVec3(_bar, "get_position");
            // 가로만 옮기므로 가로값이 바뀌었을 때만 새 기준으로 삼음(세로 등장 애니메이션 때 이미 옮긴 값을 기준으로 착각해 두 번 옮기던 문제)
            if (!_barHas || Math.Abs(p.x - _barLast.x) > 0.5f) { _barNative = p; _barHas = true; }
            var want = _barNative;
            want.y = p.y; want.z = p.z;
            want.x += Plugin.GridShiftX.Value * U.ScreenH() / 1440f;
            if (Math.Abs(want.x - p.x) > 0.3f || Math.Abs(want.y - p.y) > 0.3f) U.SetVec3(_bar, "set_position", want);
            _barLast = want;
        }

        static bool FindParts()
        {
            _bar = U.Parent(_frameObj);
            if (_bar == IntPtr.Zero) return false;
            _viewport = U.FindChild(_bar, ViewportRel);
            _content = _viewport == IntPtr.Zero ? IntPtr.Zero : U.FindChild(_viewport, "Content");
            if (_viewport == IntPtr.Zero || _content == IntPtr.Zero)
            {
                if (!_loggedMissing) { _loggedMissing = true; Plugin.L.LogInfo("부대창 칸 영역을 못 찾음: " + U.PathOf(_bar)); }
                return false;
            }
            _scroll = U.FindChild(_bar, ScrollRel);
            _hbar = _scroll == IntPtr.Zero ? IntPtr.Zero : U.FindChild(_scroll, "Scrollbar Horizontal");
            _build = U.FindChild(_bar, "BuildButtonModule");
            _toggle = U.FindChild(_bar, ToggleRel);
            return true;
        }

        static float _goodW, _goodH;
        static bool Init()
        {
            _goodW = _goodH = 0;
            _frameOrig = U.WorldCorners(_frameObj);
            var vc = U.WorldCorners(_viewport);
            CollectSlots();
            if (_frameOrig == null || vc == null || _slots.Count == 0) return false;
            var s0 = U.WorldCorners(_slots[0]);
            _padL = Math.Max(0, s0[0].x - vc[0].x);
            _padTop = Math.Max(0, vc[1].y - s0[1].y);
            float sh = s0[2].y - s0[0].y;
            if (_padL > sh * 0.3f || _padTop > sh * 0.3f) { _padL = _padTop = sh * 0.04f; } // 스크롤된 상태였으면 기본값
            _mL = vc[0].x - _frameOrig[0].x; _mB = vc[0].y - _frameOrig[0].y;
            _mR = _frameOrig[2].x - vc[2].x; _mT = _frameOrig[2].y - vc[2].y;
            var fr = new V3 { x = _frameOrig[2].x, y = _frameOrig[2].y };
            if (_build != IntPtr.Zero) { var b = U.GetVec3(_build, "get_position"); _buildOff = new V3 { x = b.x - fr.x, y = b.y - fr.y }; }
            if (_toggle != IntPtr.Zero) { var g = U.GetVec3(_toggle, "get_position"); _toggleOff = new V3 { x = g.x - fr.x, y = g.y - fr.y }; }

            // 칸이 잘리지 않게 마스크/스크롤 끄기
            SetMasks(false);
            if (_hbar != IntPtr.Zero) U.SetVec3(_hbar, "set_localScale", new V3());
            _inited = true; _lastLogN = -1;
            Plugin.L.LogInfo($"부대창 그리드 준비: {U.PathOf(_bar)} build={_build != IntPtr.Zero} toggle={_toggle != IntPtr.Zero} pad=({_padL:0.#},{_padTop:0.#}) frame=({_frameOrig[0].x:0},{_frameOrig[0].y:0})-({_frameOrig[2].x:0},{_frameOrig[2].y:0})");
            return true;
        }

        static void SetMasks(bool on)
        {
            foreach (var t in new[] { _viewport, _scroll })
            {
                if (t == IntPtr.Zero) continue;
                U.SetBehaviourEnabled(t, "UnityEngine.UI", "RectMask2D", on);
                U.SetBehaviourEnabled(t, "UnityEngine.UI", "Mask", on);
            }
            if (_scroll != IntPtr.Zero) U.SetBehaviourEnabled(_scroll, "UnityEngine.UI", "ScrollRect", on);
        }

        // 부대 지정 묶음(Ctrl+숫자)은 원래 한 줄 배치용 배경(줄무늬+날개 장식)과 번호표를 가짐.
        // 칸을 격자로 옮긴 뒤에도 배경은 제자리에 남아 칸 사이에 깨진 흔적처럼 보였음: 배경은 숨기고 번호표는 묶음 첫 칸 왼쪽 아래로.
        static bool _loggedDecor;
        static void FixGroupDecor()
        {
            int ng = U.ChildCount(_content);
            for (int g = 0; g < ng; g++)
            {
                var grp = U.Child(_content, g);
                if (grp == IntPtr.Zero || !U.ActiveInHierarchy(grp)) continue;
                var bg = U.FindChild(grp, "BG");
                if (bg != IntPtr.Zero && Math.Abs(U.GetVec3(bg, "get_localScale").x) > 0.001f)
                {
                    U.SetVec3(bg, "set_localScale", new V3 { x = 0, y = 0, z = 1 });
                    if (!_loggedDecor) { _loggedDecor = true; Plugin.L.LogInfo("부대 지정 묶음 배경 숨김: " + U.Name(grp)); }
                }
                var nf = U.FindChild(grp, "NumberFrame");
                if (nf == IntPtr.Zero || !U.ActiveInHierarchy(nf)) continue;
                var cc = U.FindChild(grp, "CardContainer");
                if (cc == IntPtr.Zero) continue;
                IntPtr first = IntPtr.Zero; int nc = U.ChildCount(cc);
                for (int i = 0; i < nc; i++) { var c = U.Child(cc, i); if (c != IntPtr.Zero && U.ActiveInHierarchy(c)) { first = c; break; } }
                if (first == IntPtr.Zero) continue;
                var fc = U.WorldCorners(first); var nc2 = U.WorldCorners(nf);
                if (fc == null || nc2 == null) continue;
                float k = (fc[2].y - fc[0].y) / 183f;   // 원래 배치에서 번호표는 첫 칸 왼쪽 아래에서 4px 바깥
                float dx = fc[0].x - 4 * k - nc2[0].x, dy = fc[0].y - 4 * k - nc2[0].y;
                if (Math.Abs(dx) < 0.3f && Math.Abs(dy) < 0.3f) continue;
                var q = U.GetVec3(nf, "get_position"); q.x += dx; q.y += dy; U.SetVec3(nf, "set_position", q);
            }
        }

        static readonly List<bool> _slotEmpty = new();
        static void CollectSlots()
        {
            _slots.Clear(); _slotEmpty.Clear();
            int ng = U.ChildCount(_content);
            for (int g = 0; g < ng; g++)
            {
                var grp = U.Child(_content, g);
                if (!U.ActiveInHierarchy(grp)) continue;
                int nc = U.ChildCount(grp);
                for (int c = 0; c < nc; c++)
                {
                    var cont = U.Child(grp, c);
                    if (!U.ActiveInHierarchy(cont)) continue;
                    int ns = U.ChildCount(cont);
                    for (int s = 0; s < ns; s++)
                    {
                        var slot = U.Child(cont, s);
                        if (U.ActiveInHierarchy(slot)) { _slots.Add(slot); _slotEmpty.Add(U.Name(cont).Contains("Empty")); }
                    }
                }
            }
        }

        internal static void ResizeRect(IntPtr rt, float x, float y, float w, float h) => Resize(rt, x, y, w, h);
        static void Resize(IntPtr rt, float x, float y, float wantW, float wantH)
        {
            var c = U.WorldCorners(rt);
            if (c == null) return;
            float curW = c[2].x - c[0].x, curH = c[2].y - c[0].y;
            if (Math.Abs(curW - wantW) > 0.5f || Math.Abs(curH - wantH) > 0.5f)
            {
                var r = U.Rect(rt);
                float sx = r.w > 0.01f ? curW / r.w : 1, sy = r.h > 0.01f ? curH / r.h : 1;
                if (sx <= 0.0001f || sy <= 0.0001f) return;
                U.IgnoreLayout(rt);   // 부모 레이아웃이 크기를 되돌리며 깜빡이는 것 방지
                Diag.Hit("크기변경:" + U.Name(rt));
                U.SetSize(rt, 0, wantW / sx);
                U.SetSize(rt, 1, wantH / sy);
                c = U.WorldCorners(rt);
            }
            float dx = x - c[0].x, dy = y - c[0].y;
            if (Math.Abs(dx) < 0.3f && Math.Abs(dy) < 0.3f) return;
            var p = U.GetVec3(rt, "get_position"); p.x += dx; p.y += dy; U.SetVec3(rt, "set_position", p);
        }

        static void PlaceAt(IntPtr tr, float x, float y)
        {
            if (tr == IntPtr.Zero) return;
            var p = U.GetVec3(tr, "get_position");
            if (Math.Abs(p.x - x) < 0.3f && Math.Abs(p.y - y) < 0.3f) return;
            p.x = x; p.y = y; U.SetVec3(tr, "set_position", p);
        }

        static void Restore()
        {
            _applied = false;
            try
            {
                if (!U.Alive(_frameObj) || _frameOrig == null) return;
                var fo = _frameOrig;
                Resize(_frameObj, fo[0].x, fo[0].y, fo[2].x - fo[0].x, fo[2].y - fo[0].y);
                PlaceAt(_build, fo[2].x + _buildOff.x, fo[2].y + _buildOff.y);
                PlaceAt(_toggle, fo[2].x + _toggleOff.x, fo[2].y + _toggleOff.y);
                SetMasks(true);
                if (_hbar != IntPtr.Zero) U.SetVec3(_hbar, "set_localScale", new V3 { x = 1, y = 1, z = 1 });
                if (_content != IntPtr.Zero) { int ng = U.ChildCount(_content); for (int g = 0; g < ng; g++) { var bg = U.FindChild(U.Child(_content, g), "BG"); if (bg != IntPtr.Zero) U.SetVec3(bg, "set_localScale", new V3 { x = 1, y = 1, z = 1 }); } }
                if (_content != IntPtr.Zero) U.MarkLayout(_content);
                if (_barHas && U.Alive(_bar)) { U.SetVec3(_bar, "set_position", _barNative); _barHas = false; }
                Plugin.L.LogInfo("부대창 배치를 원래대로 되돌림");
            }
            finally { _inited = false; }
        }
    }

    // 우하단 창(EntityContextMenu) 정리
    //  - 아무것도 선택 안 함: 원래 자리 그대로
    //  - 유닛/건물 선택: 정보·명령·생산 창을 부대창 오른쪽에 두 칸으로 나란히 배치
    //      왼쪽 칸: (누스피어 막대) 유닛 정보, 건물 명령 / 오른쪽 칸: 유닛 명령+워기어, 생산, 연구 등
    //    창 배경 그림은 이 두 칸을 감싸도록 옮기고 크기를 맞춤
    //  - 건설 메뉴(일꾼 B 메뉴 BuildModule 우선, 없으면 진영 건설 메뉴)는 우하단에 계속 표시, 나머지 건설 창은 숨김
    //  - 스트라타젬(F1~F3)은 항상 우하단 건설 메뉴 위
    static unsafe class SidePanel
    {
        static IntPtr _t, _mods, _strat, _fBuild, _uBuild, _prod, _agS, _agN, _info, _noo, _tip;
        static readonly List<IntPtr> _art = new();      // 배경 그림들
        static readonly List<float[]> _artInset = new(); // ECM 사각형 대비 여백(좌,하,우,상)
        static bool _wasSel, _factionBuildSeen, _touched, _fbMoved, _sel, _selCand, _lastRaw; static int _selN, _rawFlips;
        static int _errLogged;
        // 지금 우하단에 보이는 건설 메뉴: 일꾼 B 메뉴(BuildModule) 우선, 없으면 진영 건설 메뉴(FactionBuildModule)
        static IntPtr Shown
        {
            get
            {
                if (_t == IntPtr.Zero) return IntPtr.Zero;
                if (_uBuild != IntPtr.Zero && U.Alive(_uBuild) && U.ActiveInHierarchy(_uBuild)) return _uBuild;
                if (_fBuild != IntPtr.Zero && U.Alive(_fBuild) && U.ActiveInHierarchy(_fBuild) && Alpha(_fBuild) > 0.5f) return _fBuild;
                return IntPtr.Zero;
            }
        }
        internal static bool ShownIsFaction => Shown != IntPtr.Zero && Shown == _fBuild;
        // 펼침 여부: 메뉴 전체 높이가 제목줄보다 확실히 크면 펼친 것
        internal static bool UnitBuildExpanded => ExpandedMenus().Count > 0;
        // 보이는 건설 메뉴(일꾼 B 메뉴, 진영 건설 메뉴) 중 펼쳐진 것들
        internal static List<IntPtr> ExpandedMenus()
        {
            var l = new List<IntPtr>();
            if (_t == IntPtr.Zero) return l;
            foreach (var m in new[] { _uBuild, _fBuild })
                if (m != IntPtr.Zero && U.Alive(m) && U.ActiveInHierarchy(m) && Alpha(m) > 0.5f && IsExpanded(m)) l.Add(m);
            return l;
        }
        static bool IsExpanded(IntPtr b)
        {
            {
                var title = U.FindChild(b, "GenericTitleBlockToggle");
                var bc = U.WorldCorners(b); if (bc == null) return false;
                if (title == IntPtr.Zero)
                {
                    var oc = U.FindChild(b, "BuildOptionContainer"); if (oc == IntPtr.Zero) return true; if (!U.ActiveInHierarchy(oc)) return false;
                    var c = U.WorldCorners(oc); return c != null && c[2].y - c[0].y > 10 && Alpha(oc) > 0.5f;
                }
                var tc = U.WorldCorners(title); if (tc == null) return false;
                return (bc[2].y - bc[0].y) > (tc[2].y - tc[0].y) * 1.8f + 4;
            }
        }
        internal static IntPtr UnitBuild => Shown;
        internal static IntPtr Ecm => _t;
        internal static V3[] UnitBuildRect() { var b = Shown; return b == IntPtr.Zero ? null : U.WorldCorners(b); }
        internal static bool UnitBuildOpen => Shown != IntPtr.Zero;
        internal static bool IsFaction(IntPtr m) => m == _fBuild;
        internal static void Reset() { _t = IntPtr.Zero; _factionBuildSeen = false; _touched = false; _art.Clear(); _artInset.Clear(); }

        static float Alpha(IntPtr tr)
        {
            if (tr == IntPtr.Zero) return 0;
            var cg = U.GetComponent(tr, "UnityEngine", "CanvasGroup");
            return cg == IntPtr.Zero ? 1 : U.CanvasAlpha(cg);
        }
        static bool Visible(IntPtr tr) => tr != IntPtr.Zero && U.ActiveInHierarchy(tr) && Alpha(tr) > 0.5f;
        static void Hide(IntPtr tr) { var cg = tr == IntPtr.Zero ? IntPtr.Zero : U.GetComponent(tr, "UnityEngine", "CanvasGroup"); if (cg != IntPtr.Zero) U.HideCanvasGroup(cg); }

        static void Find(IntPtr f)
        {
            _t = f; _factionBuildSeen = false; _touched = false; _fbMoved = false; _art.Clear(); _artInset.Clear();
            if (f == IntPtr.Zero) return;
            _mods = U.FindChild(f, "Modules");
            _strat = U.FindChild(f, "StrategemActionGridModule");
            _fBuild = U.FindChild(f, "Modules/FactionBuildModule");
            _uBuild = U.FindChild(f, "Modules/BuildModule");
            _prod = U.FindChild(f, "Modules/ProductionModule");
            _agS = U.FindChild(f, "Modules/ActionGridModule_Variant_Structures");
            _agN = U.FindChild(f, "Modules/NewActionGrid");
            _info = U.FindChild(f, "Modules/EntityInfoModule");
            _noo = U.FindChild(f, "Modules/NoosphereNetworkProgressModuleNew");
            _tip = U.FindChild(f, "ContextMenuTooltip_UIArt");
            var ec = U.WorldCorners(f);
            foreach (var n in new[] { "UIArt_FrameBGContainer", "UIArt_FrameContainer", "FrameDeco" })
            {
                var a = U.FindChild(f, n);
                var ac = a == IntPtr.Zero ? null : U.WorldCorners(a);
                if (ac == null || ec == null) continue;
                _art.Add(a);
                _artInset.Add(new[] { ac[0].x - ec[0].x, ac[0].y - ec[0].y, ec[2].x - ac[2].x, ec[2].y - ac[2].y });
            }
            Plugin.L.LogInfo($"정보창 찾음: {U.PathOf(f)} 건설={_fBuild != IntPtr.Zero}/{_uBuild != IntPtr.Zero} 스트라타젬={_strat != IntPtr.Zero} 배경={_art.Count}");
        }

        static void MoveTo(IntPtr tr, float left, float bottom)
        {
            var c = U.WorldCorners(tr);
            if (c == null) return;
            float dx = left - c[0].x, dy = bottom - c[0].y;
            if (Math.Abs(dx) < 0.3f && Math.Abs(dy) < 0.3f) return;
            Diag.Hit("위치:" + U.Name(tr)); var q = U.GetVec3(tr, "get_position"); q.x += dx; q.y += dy; U.SetVec3(tr, "set_position", q);
        }
        static void Fit(float l, float b, float r, float top)
        {
            for (int i = 0; i < _art.Count; i++)
            {
                var a = _art[i]; var s = _artInset[i];
                if (!U.Alive(a)) continue;
                float L = l + s[0], B = b + s[1], R = r - s[2], T = top - s[3];
                Grid.ResizeRect(a, L, B, R - L, T - B);
            }
        }

        public static void Tick(int frame)
        {
            bool on = Plugin.SideEnabled.Value && Grid.Active;
            if (frame % (_t == IntPtr.Zero ? 10 : 30) == 5 && !FrameHook.Pre && !Hud.Shown(_t) && !Hud.Hidden(_t) && Hud.InBattle(frame))
            {
                var f = U.FindTransform(Plugin.SidePath.Value);
                var gb = Grid.Bar;
                if (f == IntPtr.Zero && gb != IntPtr.Zero) { var hud = U.Parent(gb); var sp = Plugin.SidePath.Value; if (hud != IntPtr.Zero) f = U.FindChild(hud, sp.Substring(sp.LastIndexOf('/') + 1)); }
                if (f != _t && (f != IntPtr.Zero || !U.Alive(_t))) Find(f);
            }
            if (_t == IntPtr.Zero) return;
            if (!U.Alive(_t)) { _t = IntPtr.Zero; return; }
            if (!U.ActiveInHierarchy(_t)) return;

            bool vp = Visible(_prod), va = Visible(_agS), vn = _agN != IntPtr.Zero && U.ActiveInHierarchy(_agN);
            bool raw = vp || va || vn;
            // 전환 중 투명도가 오가며 상태가 왔다갔다 하지 않도록: 선택은 3프레임, 해제는 20프레임 연속일 때만 바꿈
            if (FrameHook.Pre) { } else if (raw != _selCand) { _selCand = raw; _selN = 0; } else if (_selN < 100) _selN++;
            if (_selN >= (raw ? 3 : 20)) _sel = raw;
            if (raw != _lastRaw) { _lastRaw = raw; _rawFlips++; }
            if (frame % 600 == 0) { if (_rawFlips > 6) Plugin.L.LogWarning($"진단: 선택 신호가 10초에 {_rawFlips}번 바뀜 (prod={vp} agS={va} agN={vn} fb={Visible(_fBuild)})"); _rawFlips = 0; }
            bool sel = _sel;
            if (!sel && Visible(_fBuild) && !_fbMoved) _factionBuildSeen = true;
            if (sel != _wasSel) { _wasSel = sel; Plugin.L.LogInfo($"[f{frame}] 정보창 " + (sel ? "선택 -> 부대창 옆 두 칸, 건설 메뉴는 우하단" : "선택 해제 -> 원래 자리")); }

            var ec = U.WorldCorners(_t);
            var mc = _mods == IntPtr.Zero ? null : U.WorldCorners(_mods);
            if (ec == null || mc == null) return;
            float k = U.ScreenH() / 2156f;
            float insL = mc[0].x - ec[0].x, insB = mc[0].y - ec[0].y;   // 창 테두리와 내용 사이 여백
            float eL = ec[0].x, eB = ec[0].y, eR = ec[2].x, eT = ec[2].y;

            if (!on || !sel)
            {
                if (_touched)
                {
                    Fit(eL, eB, eR, eT);                                // 배경 원래 크기로
                    if (_fbMoved && _fBuild != IntPtr.Zero) MoveTo(_fBuild, mc[0].x, mc[0].y);
                    // 숨겼던 건설 메뉴를 게임이 다시 보이게 하면 클릭도 되게 복구
                    foreach (var b in new[] { _fBuild, _uBuild }) if (b != IntPtr.Zero && U.ActiveInHierarchy(b) && Alpha(b) > 0.5f) { var cg = U.GetComponent(b, "UnityEngine", "CanvasGroup"); if (cg != IntPtr.Zero) U.ShowCanvasGroup(cg); }
                }
                PlaceStrat(eR, eT - 23 * k);
                return;
            }
            _touched = true;

            // 1) 건설 메뉴: 우하단 원래 자리 아래쪽에 표시
            IntPtr build = IntPtr.Zero;
            if (_uBuild != IntPtr.Zero && U.ActiveInHierarchy(_uBuild)) build = _uBuild;
            else if (_factionBuildSeen && _fBuild != IntPtr.Zero && U.ActiveInHierarchy(_fBuild)) build = _fBuild;
            if (_fBuild != IntPtr.Zero && build != _fBuild && U.ActiveInHierarchy(_fBuild)) Hide(_fBuild);
            float buildTop = -1;
            if (build != IntPtr.Zero)
            {
                var cg = U.GetComponent(build, "UnityEngine", "CanvasGroup");
                if (cg != IntPtr.Zero) U.ShowCanvasGroup(cg);
                MoveTo(build, mc[0].x, mc[0].y);
                if (build == _fBuild) _fbMoved = true;
                var bc = U.WorldCorners(build); if (bc != null) buildTop = bc[2].y;
            }
            PlaceStrat(eR, buildTop > 0 ? buildTop : eB + 15 * k);

            // 2) 선택 창들을 두 칸으로
            var col1 = new List<IntPtr>(); var col2 = new List<IntPtr>();
            int nCh = _mods == IntPtr.Zero ? 0 : U.ChildCount(_mods);
            for (int i = 0; i < nCh; i++)
            {
                var m = U.Child(_mods, i);
                if (m == IntPtr.Zero || m == _fBuild || m == _uBuild || !Visible(m)) continue;
                var nm = U.Name(m);
                if (nm == "GreyOut") continue;
                var c = U.WorldCorners(m);
                if (c == null || c[2].y - c[0].y < 2 || c[2].x - c[0].x < 2) continue;
                if (m == _agS || m == _info || m == _noo) continue;   // 왼쪽 칸은 아래에서 순서대로
                col2.Add(m);
            }
            if (Visible(_agS)) col1.Add(_agS);
            if (Visible(_info)) col1.Add(_info);
            if (_noo != IntPtr.Zero && U.ActiveInHierarchy(_noo) && Alpha(_noo) > 0.01f) Hide(_noo);
            { var go = _mods == IntPtr.Zero ? IntPtr.Zero : U.FindChild(_mods, "GreyOut"); if (go != IntPtr.Zero && Math.Abs(U.GetVec3(go, "get_localScale").x) > 0.001f) { U.SetVec3(go, "set_localScale", new V3 { x = 0, y = 0, z = 1 }); Plugin.L.LogInfo("워기어 회색 덮개(GreyOut) 숨김"); } }
            // 워기어 창을 열면 화면을 어둡게 덮는 반투명 판: 배치를 바꾼 뒤에는 엉뚱한 곳을 덮으므로 크기를 0으로(게임이 다시 건드리지 않음)
            if (_agN != IntPtr.Zero) { var fd = U.FindChild(_agN, "UpgradesContainer/FocusFrame/FocusDarkening"); if (fd != IntPtr.Zero && Math.Abs(U.GetVec3(fd, "get_localScale").x) > 0.001f) { U.SetVec3(fd, "set_localScale", new V3 { x = 0, y = 0, z = 1 }); Plugin.L.LogInfo("워기어 어둡게 덮는 판 숨김"); } }   // 네트워크 강도 막대는 다른 곳에도 있으므로 숨김
            // 오른쪽 칸: 명령(NewActionGrid)을 맨 아래, 나머지는 위로
            if (col2.Remove(_agN)) col2.Insert(0, _agN);
            if (col1.Count == 0 && col2.Count == 0) return;
            if (col1.Count == 0) { col1.AddRange(col2); col2.Clear(); }

            float gap = 6 * k;
            float x1 = Grid.FrameRight + Plugin.SideGap.Value + insL;
            float colW = 0;
            float y = eB + insB, top = y;
            foreach (var m in col1) { MoveTo(m, x1, y); var c = U.WorldCorners(m); if (c == null) continue; y = c[2].y; colW = Math.Max(colW, c[2].x - c[0].x); }
            top = Math.Max(top, y);
            float x2 = x1 + colW + gap, right = x1 + colW;
            y = eB + insB;
            foreach (var m in col2) { MoveTo(m, x2, y); var c = U.WorldCorners(m); if (c == null) continue; y = c[2].y; right = Math.Max(right, c[2].x); }
            top = Math.Max(top, y);
            Fit(x1 - insL, eB, right + insL, top + insB);

            // 정보창 마우스오버 설명창: 두 칸 위로
            if (_tip == IntPtr.Zero) _tip = U.FindChild(_t, "ContextMenuTooltip_UIArt");
            if (_tip != IntPtr.Zero && U.ActiveInHierarchy(_tip))
            {
                // 정보·명령 칸 위에 뜬 설명창만 위로 올림(가로 위치는 그대로). 건설 메뉴 설명창은 건드리지 않음
                var tc = U.WorldCorners(_tip);
                // 워기어(U)를 펼치면 명령 칸 위로 장비 목록이 솟아오름: 그 위쪽 끝보다 더 위로 올려 가리지 않게
                float wgTop = WargearTop();
                float wantB = Math.Max(top + insB, wgTop) + 8 * k;
                bool overCols = tc != null && tc[0].x < right + insL && tc[2].x > x1 - insL;
                if (overCols && tc[0].y < wantB - 0.5f) { Diag.Hit("위치:설명창"); var q = U.GetVec3(_tip, "get_position"); q.y += wantB - tc[0].y; U.SetVec3(_tip, "set_position", q); }
            }
        }

        // 펼쳐진 워기어 목록의 맨 위(월드 y). 없으면 0
        static IntPtr _wgCont;
        static float WargearTop()
        {
            if (_agN == IntPtr.Zero || !U.Alive(_agN) || !U.ActiveInHierarchy(_agN)) return 0;
            if (_wgCont == IntPtr.Zero || !U.Alive(_wgCont)) _wgCont = U.FindChild(_agN, "UpgradesContainer");
            if (_wgCont == IntPtr.Zero || !U.ActiveInHierarchy(_wgCont)) return 0;
            float best = 0, maxH = U.ScreenH() * 0.6f;
            void Scan(IntPtr tr, int d)
            {
                int n = U.ChildCount(tr);
                for (int i = 0; i < n; i++)
                {
                    var c = U.Child(tr, i);
                    if (c == IntPtr.Zero || !U.ActiveInHierarchy(c)) continue;
                    if (U.Name(c).Contains("Darkening")) continue;
                    var w = U.WorldCorners(c);
                    if (w != null)
                    {
                        float h = w[2].y - w[0].y, wd = w[2].x - w[0].x;
                        if (h > 8 && wd > 8 && h < maxH) best = Math.Max(best, w[2].y);
                    }
                    if (d < 3) Scan(c, d + 1);
                }
            }
            Scan(_wgCont, 0);
            return best;
        }

        internal static IntPtr AgN => _agN != IntPtr.Zero && U.Alive(_agN) ? _agN : IntPtr.Zero;
        static void PlaceStrat(float right, float bottom)
        {
            if (_strat == IntPtr.Zero || !U.Alive(_strat) || !U.ActiveInHierarchy(_strat)) return;
            var s = U.WorldCorners(_strat);
            if (s == null) return;
            float dx = right - s[2].x, dy = bottom - s[0].y;
            if (Math.Abs(dx) < 0.3f && Math.Abs(dy) < 0.3f) return;
            Diag.Hit("위치:스트라타젬"); var q = U.GetVec3(_strat, "get_position"); q.x += dx; q.y += dy; U.SetVec3(_strat, "set_position", q);
        }
    }
    // 일꾼(오크·메카니쿠스 등)을 골라 BuildModule 이 있을 때, 유닛 명령과 건설 단축키가 같은 키면:
    //  - 건설 메뉴를 펼친 상태(B): 건설 단축키 우선 -> 겹치는 유닛 명령을 잠시 끔
    //  - 접힌 상태: 유닛 명령(공격이동 등) 우선 -> 겹치는 건설 단축키를 잠시 끔
    // 일꾼이 아니면 아무것도 끄지 않음(원래 동작). 내 컴퓨터의 입력 처리만 바꾸며 게임 데이터나 네트워크는 건드리지 않음
    static unsafe class BuildKeys
    {
        static readonly List<string> _orderConf = new(), _buildConf = new();
        static DateTime _defT, _cusT;
        static readonly List<IntPtr> _disabled = new();
        static IntPtr[] _assets = Array.Empty<IntPtr>();
        static int _assetFrame = -100000;
        static int _state;   // 0: 원래대로, 1: 유닛 명령 끔(건설 우선), 2: 건설 끔(명령 우선)

        static string DefaultsPath => Path.Combine(Paths.ConfigPath, "DoW4_DefaultBindings.json");
        static string CustomPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DawnOfWar4", "HotkeyPreset_Custom.json");

        static void LoadIfChanged()
        {
            try
            {
                if (!File.Exists(DefaultsPath)) return;
                var dt = File.GetLastWriteTimeUtc(DefaultsPath);
                var ct = File.Exists(CustomPath) ? File.GetLastWriteTimeUtc(CustomPath) : default;
                if (dt == _defT && ct == _cusT) return;
                _defT = dt; _cusT = ct;
                var eff = new Dictionary<string, (string action, string path)>();
                void Read(string file)
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
                    foreach (var b in doc.RootElement.GetProperty("bindings").EnumerateArray())
                    {
                        if (b.TryGetProperty("modifier", out _)) continue;   // Ctrl 조합 키는 건설 키와 겹치지 않음
                        var id = b.GetProperty("id").GetString(); var act = b.GetProperty("action").GetString(); var path = b.TryGetProperty("path", out var pp) ? pp.GetString() : "";
                        if (id != null && act != null) eff[id] = (act, path ?? "");
                    }
                }
                Read(DefaultsPath);
                if (File.Exists(CustomPath)) Read(CustomPath);
                var buildKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var orderKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var v in eff.Values)
                {
                    if (!v.path.StartsWith("<Keyboard>")) continue;
                    if (v.action.StartsWith("InGameCommandsBuilding/") && !v.action.Contains("/Wargear_")) buildKeys.Add(v.path);
                    else if (v.action.StartsWith("InGameCommands/")) orderKeys.Add(v.path);
                }
                var oc = new HashSet<string>(); var bc = new HashSet<string>();
                foreach (var v in eff.Values)
                {
                    if (v.action.StartsWith("InGameCommands/") && buildKeys.Contains(v.path)) oc.Add(v.action);
                    if (v.action.StartsWith("InGameCommandsBuilding/") && !v.action.Contains("/Wargear_") && orderKeys.Contains(v.path)) bc.Add(v.action);
                }
                _orderConf.Clear(); _orderConf.AddRange(oc); _buildConf.Clear(); _buildConf.AddRange(bc);
                var wk = new string[WargearKeys.N];
                foreach (var v in eff.Values)
                {
                    var mm = System.Text.RegularExpressions.Regex.Match(v.action, @"/Wargear_Slot_(\d+)$");
                    if (mm.Success && int.TryParse(mm.Groups[1].Value, out var si) && si < WargearKeys.N && v.path.StartsWith("<Keyboard>") && wk[si] == null) wk[si] = v.path;
                }
                WargearKeys.SetKeys(wk);
                var bpaths = new List<string>(); string toggle = "<Keyboard>/b";
                foreach (var v in eff.Values) { if (v.action.StartsWith("InGameCommandsBuilding/") && !v.action.Contains("/Wargear_")) bpaths.Add(v.path); if (v.action == "Gameplay/OpenBuildMenu" && v.path.StartsWith("<Keyboard>")) toggle = v.path; }
                BuildMenuAuto.SetKeys(bpaths, toggle);
                Plugin.L.LogInfo($"겹치는 단축키: 유닛 명령 [{string.Join(", ", _orderConf)}] / 건설 [{string.Join(", ", _buildConf)}]");
            }
            catch (Exception e) { Plugin.L.LogWarning("단축키 파일 읽기 실패: " + e.Message); }
        }

        public static void Tick(int frame)
        {
            if (frame % 120 == 1) LoadIfChanged();
            if (!_dumped && frame > 600 && frame % 120 == 7) { _dumped = true; DumpActions(); }
            int want = 0;
            if (Plugin.BuildKeyPriority.Value && SidePanel.UnitBuildOpen) want = SidePanel.UnitBuildExpanded ? 1 : 2;
            if (want != _state)
            {
                Restore();
                _state = want;
                if (want != 0) Plugin.L.LogInfo(want == 1 ? "건설 메뉴 펼침: 건설 단축키 우선" : "건설 메뉴 접힘: 유닛 명령 우선");
                else Plugin.L.LogInfo("일꾼 선택 해제: 단축키 원래대로");
            }
            if (_state == 0) return;
            var list = _state == 1 ? _orderConf : _buildConf;
            if (list.Count == 0) return;
            bool dead = _assets.Length == 0; foreach (var a in _assets) if (!U.Alive(a)) { dead = true; break; }
            if (dead && frame - _assetFrame > 120) { _assetFrame = frame; _assets = FindAssets(); }   // 전체 에셋 검색은 무거우므로 필요할 때만
            foreach (var asset in _assets)
            {
                if (!U.Alive(asset)) continue;
                foreach (var name in list)
                {
                    var act = U.FindAction(asset, name);
                    if (act == IntPtr.Zero || !U.ActionEnabled(act)) continue;
                    U.ActionCall(act, "Disable");
                    if (!_disabled.Contains(act)) _disabled.Add(act);
                }
            }
        }

        static void Restore()
        {
            foreach (var act in _disabled)
            {
                try { var map = U.ActionMap(act); if (map == IntPtr.Zero || U.MapEnabled(map)) U.ActionCall(act, "Enable"); } catch { }
            }
            _disabled.Clear();
        }
        // 게임의 전체 단축키 목록(동작 이름, id, 기본 키)을 런처가 읽을 수 있게 저장: BepInEx\input_actions.json
        static bool _dumped;
        static void DumpActions()
        {
            try
            {
                var sb = new StringBuilder("[");
                int n = 0;
                foreach (var a in FindAssets())
                {
                    if (!U.Alive(a)) continue;
                    var js = U.AssetJson(a);
                    if (string.IsNullOrEmpty(js) || !js.Contains("\"maps\"")) continue;
                    if (n++ > 0) sb.Append(',');
                    sb.Append(js);
                }
                sb.Append(']');
                if (n == 0) return;
                File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "input_actions.json"), sb.ToString(), new UTF8Encoding(false));
                Plugin.L.LogInfo($"게임 단축키 목록 저장: input_actions.json ({n}개 묶음)");
            }
            catch (Exception e) { Plugin.L.LogWarning("단축키 목록 저장 실패: " + e.Message); }
        }
        static IntPtr[] FindAssets()
        {
            var arr = U.FindAllAssets("UnityEngine.InputSystem", "InputActionAsset");
            int n = Il2Cpp.ArrayLength(arr);
            var r = new IntPtr[n];
            for (int i = 0; i < n; i++) r[i] = Il2Cpp.ArrayGet(arr, i);
            return r;
        }
    }

    // 워기어 구매 키 여러 칸을 같은 키(예: I)로 묶었을 때: 아직 안 산 첫 칸의 구매 키만 켜 두고 같은 키의 나머지는 이 PC에서 잠시 끔.
    // 한 번 누르면 게임에는 그 칸의 구매 명령 하나만 감(칸마다 다른 키를 쓴 것과 같음). 다른 키로 둔 칸은 건드리지 않음.
    static unsafe class WargearKeys
    {
        internal const int N = 10;
        static readonly string[] _keys = new string[N];
        static bool _anyShared;
        static readonly List<IntPtr> _off = new();
        static IntPtr[] _assets = Array.Empty<IntPtr>();
        static int _assetFrame = -100000, _lastPick = -2;
        static string _lastLayout = "";

        public static void SetKeys(string[] keys)
        {
            Array.Copy(keys, _keys, N);
            var seen = new Dictionary<string, int>(); _anyShared = false;
            foreach (var k in keys) { if (k == null) continue; seen.TryGetValue(k, out var c); seen[k] = c + 1; if (c >= 1) _anyShared = true; }
            if (!_anyShared) Restore();
        }

        public static void Tick(int frame)
        {
            if (!_anyShared) return;
            // 꺼 둔 키가 다시 켜졌는지는 매 프레임 확인(가벼움), 워기어 창 읽기는 3프레임마다
            foreach (var act in _off) if (U.ActionEnabled(act)) U.ActionCall(act, "Disable");
            if (frame % 3 != 0) return;
            var opts = Options(out var empty);
            if (opts == 0) { if (_off.Count > 0) { Restore(); _lastPick = -2; } return; }

            // 같은 키 묶음마다: 그 묶음에서 빈 칸의 첫 번째 구매 키만 남김
            var want = new HashSet<int>();     // 끌 칸 번호
            var picks = new List<string>();
            var groups = new Dictionary<string, List<int>>();
            for (int i = 0; i < N; i++) { if (_keys[i] == null) continue; if (!groups.TryGetValue(_keys[i], out var l)) groups[_keys[i]] = l = new List<int>(); l.Add(i); }
            foreach (var g in groups)
            {
                if (g.Value.Count < 2) continue;
                int keep = -1;
                foreach (var i in g.Value) if (i < opts && empty[i]) { keep = i; break; }
                if (keep < 0) keep = g.Value[0];   // 모두 샀으면 하나만 남겨 한 번에 여러 명령이 가지 않게
                foreach (var i in g.Value) if (i != keep) want.Add(i);
                picks.Add($"{g.Key.Replace("<Keyboard>/", "")}→{keep + 1}");
            }
            int sig = 0; foreach (var i in want) sig = sig * 31 + i + 1;
            if (sig != _lastPick)
            {
                _lastPick = sig;
                Restore();
                bool dead = _assets.Length == 0; foreach (var a in _assets) if (!U.Alive(a)) { dead = true; break; }
                if (dead) { _assetFrame = frame; _assets = BuildKeysAssets(); }
                foreach (var a in _assets)
                {
                    if (!U.Alive(a)) continue;
                    foreach (var i in want)
                    {
                        var act = U.FindAction(a, "Wargear_Slot_" + i);
                        if (act != IntPtr.Zero && !_off.Contains(act)) _off.Add(act);
                    }
                }
                Plugin.L.LogInfo($"워기어 순서 구매: {string.Join(", ", picks)} (옵션 {opts}개)");
            }
            // 게임이 메뉴를 열 때 묶음 전체를 다시 켤 수 있으므로 매 프레임 확인
            foreach (var act in _off) if (U.ActionEnabled(act)) U.ActionCall(act, "Disable");
        }

        // 워기어 창의 구매 옵션을 화면 순서대로 모으고, 각 옵션이 속한 칸이 비어 있는지 기록
        static readonly bool[] _empty = new bool[N];
        static int Options(out bool[] empty)
        {
            empty = _empty; Array.Clear(_empty, 0, N);
            var ag = SidePanel.AgN;
            if (ag == IntPtr.Zero || !U.ActiveInHierarchy(ag)) return 0;
            int k = 0; var layout = new StringBuilder();
            foreach (var sec in new[] { "UpgradesContainer/PRIMARY_UpgradeSlotsSection_Container/PRIMARY_UpgradeSlotsSection", "UpgradesContainer/ATTACHED_UpgradeSlotsSection_Container/ATTACHED_UpgradeSlotsSection" })
            {
                var s = U.FindChild(ag, sec);
                if (s == IntPtr.Zero || !U.ActiveInHierarchy(s)) continue;
                int ns = U.ChildCount(s);
                for (int i = 0; i < ns && k < N; i++)
                {
                    var slot = U.Child(s, i);
                    if (slot == IntPtr.Zero || !U.ActiveInHierarchy(slot) || !U.Name(slot).StartsWith("Upgrade_SingleSlot")) continue;
                    var plus = U.FindChild(slot, "SlotContainer/Slot(Single)/UpgradeSlotItem_V3");
                    bool isEmpty = plus != IntPtr.Zero && U.ActiveInHierarchy(plus) && Alpha(plus) > 0.5f;
                    var oc = U.FindChild(slot, "SlotContainer/OptionsContainer");
                    if (oc == IntPtr.Zero) continue;
                    int no = U.ChildCount(oc);
                    layout.Append(isEmpty ? '[' : '(');
                    for (int j = 0; j < no && k < N; j++)
                    {
                        var o = U.Child(oc, j);
                        if (o == IntPtr.Zero || !U.ActiveInHierarchy(o) || !U.Name(o).StartsWith("UpgradeOptionItem")) continue;
                        empty[k++] = isEmpty;
                        var lab = U.FindChild(o, "ControlsInfo/ContentGroup/InputText_Primary");
                        layout.Append(lab == IntPtr.Zero ? "?" : U.TmpText(lab)).Append(' ');
                    }
                    layout.Append(isEmpty ? "] " : ") ");
                }
            }
            var ls = layout.ToString();
            if (k > 0 && ls != _lastLayout) { _lastLayout = ls; Plugin.L.LogInfo($"워기어 칸(빈 칸 [ ], 산 칸 ( ), 옵션 키 표시): {ls}"); }
            return k;
        }
        static float Alpha(IntPtr tr) { var cg = U.GetComponent(tr, "UnityEngine", "CanvasGroup"); return cg == IntPtr.Zero ? 1f : U.CanvasAlpha(cg); }

        static IntPtr[] BuildKeysAssets()
        {
            var arr = U.FindAllAssets("UnityEngine.InputSystem", "InputActionAsset");
            int n = Il2Cpp.ArrayLength(arr); var r = new IntPtr[n];
            for (int i = 0; i < n; i++) r[i] = Il2Cpp.ArrayGet(arr, i);
            return r;
        }
        static void Restore()
        {
            foreach (var act in _off) { try { var map = U.ActionMap(act); if (map == IntPtr.Zero || U.MapEnabled(map)) U.ActionCall(act, "Enable"); } catch { } }
            _off.Clear();
        }
    }

    // 멀티플레이 > 빠른 경기의 '매치 유형 선택' 창: 체크 상태를 기억했다가 창이 다시 열리면 그대로 되살림.
    // 사용자가 직접 체크박스를 누르는 것과 같은 화면 조작만 하며, 게임 데이터나 통신은 건드리지 않음.
    static unsafe class MatchTypes
    {
        static string File_ => Path.Combine(Paths.ConfigPath, "DoW4_MatchTypes.txt");
        static Dictionary<string, bool> _saved;
        static bool _open; static int _checks; static string _openSig = "";
        static readonly Dictionary<string, bool> _cur = new();
        static int _diagLogs;

        static void Load()
        {
            _saved = new Dictionary<string, bool>();
            try { if (File.Exists(File_)) foreach (var line in File.ReadAllLines(File_)) { var i = line.IndexOf('='); if (i > 0) _saved[line.Substring(0, i)] = line.Substring(i + 1).Trim() == "1"; } } catch { }
        }

        public static void Tick(int frame)
        {
            // 전체 체크박스 검색은 무거우므로(30~100ms) 메뉴 화면에서 클릭/Enter 를 뗀 직후에만 몇 번 찾음. 대전·리플레이 중에는 하지 않음
            bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x0D) & 0x8000) != 0;
            if (_wasDown && !down) _clickAt = frame;
            _wasDown = down;
            if (_open)
            {
                // 창이 열려 있는 동안은 찾아 둔 체크박스만 확인(가벼움)
                foreach (var f in _tgs) if (!U.Alive(f.tg) || !U.ActiveInHierarchy(f.tr)) { Close(); return; }
                if (frame % (_checks < 3 ? 15 : 5) == 0) Check();
                return;
            }
            int since = frame - _clickAt;
            if (since != 12 && since != 40 && since != 100) return;
            if (Hud.InBattle(frame)) return;
            if (_saved == null) Load();
            var arr = U.FindAll("UnityEngine.UI", "Toggle");
            int n = arr == IntPtr.Zero ? 0 : Il2Cpp.ArrayLength(arr);
            var found = new List<(IntPtr tg, float y, string path)>();
            var others = new List<string>();
            for (int i = 0; i < n; i++)
            {
                var tg = Il2Cpp.ArrayGet(arr, i);
                if (tg == IntPtr.Zero) continue;
                var tr = U.TransformOf(tg);
                if (tr == IntPtr.Zero || !U.ActiveInHierarchy(tr)) continue;
                var path = U.PathOf(tr);
                var c = U.WorldCorners(tr);
                if (path.IndexOf("Matchmaking", StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf("MatchType", StringComparison.OrdinalIgnoreCase) >= 0)
                    found.Add((tg, c == null ? 0 : c[0].y, path));
                else if (others.Count < 12) others.Add(path);
            }
            if (found.Count == 0)
            {
                if (_open) Close();
                // 창 이름을 아직 모를 때를 대비해, 체크박스 묶음이 보이면 몇 번만 경로를 기록
                if (others.Count >= 3 && _diagLogs < 3)
                {
                    var sig = string.Join("|", others);
                    if (sig != _openSig) { _openSig = sig; _diagLogs++; Plugin.L.LogInfo("체크박스 화면(매치 유형 창 찾기용): " + string.Join(" ; ", others)); }
                }
                return;
            }
            found.Sort((a, b) => b.y.CompareTo(a.y));   // 위에서 아래 순서
            _tgs.Clear(); foreach (var f in found) _tgs.Add((f.tg, U.TransformOf(f.tg), f.path));
            _open = true; _checks = 0; _cur.Clear();
            Check();
        }
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        static bool _wasDown; static int _clickAt = -1000;
        static readonly List<(IntPtr tg, IntPtr tr, string path)> _tgs = new();

        static void Check()
        {
            var found = _tgs;
            string Key(int i) => $"n{found.Count}_{i}";
            // 창이 뜬 직후 게임이 기본값을 한 번 더 넣을 수 있어 처음 세 번(약 0.5초)은 저장값을 다시 맞춤. 그 뒤 사용자가 바꾼 값을 기록
            if (_checks < 3)
            {
                int applied = 0;
                for (int i = 0; i < found.Count; i++)
                    if (_saved.TryGetValue(Key(i), out var want) && U.ToggleOn(found[i].tg) != want) { U.SetToggle(found[i].tg, want); applied++; }
                if (_checks == 0 || applied > 0) Plugin.L.LogInfo($"매치 유형 창: 체크박스 {found.Count}개, 저장값 {applied}개 되살림 ({found[0].path})");
                _checks++;
                return;
            }
            for (int i = 0; i < found.Count; i++) _cur[Key(i)] = U.ToggleOn(found[i].tg);
        }

        static void Close()
        {
            _open = false;
            if (_cur.Count == 0) return;
            bool changed = false;
            foreach (var kv in _cur) if (!_saved.TryGetValue(kv.Key, out var v) || v != kv.Value) { _saved[kv.Key] = kv.Value; changed = true; }
            if (!changed) return;
            try
            {
                var sb = new StringBuilder();
                foreach (var kv in _saved) sb.Append(kv.Key).Append('=').Append(kv.Value ? "1" : "0").Append("\r\n");
                File.WriteAllText(File_, sb.ToString());
                Plugin.L.LogInfo("매치 유형 선택 저장: " + string.Join(", ", _cur));
            }
            catch (Exception e) { Plugin.L.LogWarning("매치 유형 저장 실패: " + e.Message); }
        }
    }

    // 일꾼 건설 메뉴는 늘 접힌 상태로 유지:
    //  - 일꾼을 새로 골랐는데 펼쳐져 있으면 접음
    //  - B로 펼친 뒤 건설 단축키(또는 메뉴 버튼 클릭)로 배치를 시작하고,
    //    지형을 클릭해 배치하거나(Shift 누른 연속 배치는 제외) 우클릭/ESC로 취소하면 다시 접음
    // 접을 때는 게임의 '건설 메뉴 열기' 키(기본 B)를 한 번 눌러 게임 자체 동작으로 접음
    static unsafe class BuildMenuAuto
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

        static bool _wasOpen, _placing, _lDown, _rDown, _escDown;
        static int _collapseAt = -1, _sentAt = -1000, _tries;
        static readonly HashSet<int> _buildVk = new();
        static int _toggleVk = 0x42; // B
        static readonly Dictionary<int, bool> _prev = new();

        public static void SetKeys(IEnumerable<string> buildPaths, string togglePath)
        {
            _buildVk.Clear();
            foreach (var p in buildPaths) { var v = Vk(p); if (v != 0) _buildVk.Add(v); }
            var tv = Vk(togglePath); if (tv != 0) _toggleVk = tv;
        }
        static int Vk(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("<Keyboard>/")) return 0;
            var k = path.Substring(11).ToLowerInvariant();
            if (k.Length == 1 && k[0] >= 'a' && k[0] <= 'z') return char.ToUpperInvariant(k[0]);
            if (k.Length == 1 && k[0] >= '0' && k[0] <= '9') return k[0];
            if (k.Length >= 2 && k[0] == 'f' && int.TryParse(k.Substring(1), out var n) && n >= 1 && n <= 12) return 0x70 + n - 1;
            return 0;
        }
        static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        static bool Pressed(int vk) { bool d = Down(vk); _prev.TryGetValue(vk, out var was); _prev[vk] = d; return d && !was; }
        static bool Focused()
        {
            var h = GetForegroundWindow(); GetWindowThreadProcessId(h, out var pid);
            return pid == (uint)Environment.ProcessId;
        }
        static bool MouseOver(V3[] c)
        {
            if (c == null || !GetCursorPos(out var p)) return false;
            var h = GetForegroundWindow(); ScreenToClient(h, ref p);
            float x = p.X, y = U.ScreenH() - p.Y;
            return x >= c[0].x && x <= c[2].x && y >= c[0].y && y <= c[2].y;
        }

        static bool _wasExp; static int _userOpen = -1000;
        public static void Tick(int frame)
        {
            if (!Plugin.AutoCollapse.Value) return;
            bool open = SidePanel.UnitBuildOpen;
            bool expanded = open && SidePanel.UnitBuildExpanded;
            if (!open) { _wasOpen = false; _placing = false; _collapseAt = -1; return; }
            if (!_wasOpen) { _wasOpen = true; if (expanded) Schedule(frame, 2, "일꾼 선택"); }
            if (!Focused()) return;

            bool l = Down(0x01), r = Down(0x02), esc = Down(0x1B);
            bool lClick = l && !_lDown, rClick = r && !_rDown, escHit = esc && !_escDown;
            _lDown = l; _rDown = r; _escDown = esc;
            var bc = SidePanel.UnitBuildRect();

            // 사용자가 직접 펼친 것(B키, 제목줄 클릭)이 아닌데 펼쳐지면(유닛 선택 때 게임이 펼침) 바로 접음
            if (Pressed(_toggleVk) || (!expanded && lClick && MouseOver(bc))) _userOpen = frame;
            if (expanded && !_wasExp && frame - _userOpen > 20) Schedule(frame, 2, "선택 시 자동 펼침");
            _wasExp = expanded;

            if (expanded)
            {
                foreach (var vk in _buildVk) if (Pressed(vk)) { _placing = true; }
                if (lClick && MouseOver(bc)) _placing = true;                 // 메뉴 버튼 클릭으로 배치 시작
                else if (_placing && lClick && !Down(0x10)) { _placing = false; Schedule(frame, 6, "배치"); }
                else if (!_placing && lClick) Schedule(frame, 6, "다른 곳 클릭(선택 변경)");
                if (rClick || escHit) { _placing = false; Schedule(frame, 6, "취소"); }
                for (int d = 0x30; d <= 0x39; d++) if (Pressed(d)) Schedule(frame, 6, "부대 번호 선택");
            }
            else { _placing = false; foreach (var vk in _buildVk) Pressed(vk); }

            if (_collapseAt >= 0 && frame >= _collapseAt)
            {
                _collapseAt = -1;
                if (SidePanel.UnitBuildOpen && SidePanel.UnitBuildExpanded && Environment.TickCount64 - _sentMs > 300)
                {
                    // 방법을 차례로 시도하고, 실제로 접힌 방법을 기억해 다음부터 먼저 씀
                    //  0: 게임의 건설 메뉴 토글(B키가 하는 일) 직접 호출  1: B키 누름(몇 프레임 유지)  2: 제목줄 버튼
                    int method = (_good >= 0 ? _good : 0 + _tries) % 3;
                    if (_good >= 0 && _tries > 0) method = (_good + _tries) % 3;
                    bool done = false;
                    if (method == 0) done = BuildMenuApi.ViaViewModel(SidePanel.Ecm, SidePanel.UnitBuild, SidePanel.ShownIsFaction);
                    if (method == 2) foreach (var m in SidePanel.ExpandedMenus()) done |= BuildMenuApi.ClickTitle(m);
                    if (method == 1 || !done) { method = 1; keybd_event((byte)_toggleVk, 0, 0, UIntPtr.Zero); _keyUpAt = frame + 4; }
                    _lastMethod = method; _sentMs = Environment.TickCount64; _checkPending = true; _tries++;
                    Plugin.L.LogInfo("건설 메뉴 접기 시도: " + (method == 0 ? "게임 토글 호출" : method == 1 ? "B키" : "제목줄 버튼"));
                }
            }
            if (_keyUpAt >= 0 && frame >= _keyUpAt) { _keyUpAt = -1; keybd_event((byte)_toggleVk, 0, 2, UIntPtr.Zero); }
            // 0.7초 뒤 확인: 접혔으면 그 방법을 기억, 아니면 다음 방법으로 재시도(최대 3번)
            if (_checkPending && Environment.TickCount64 - _sentMs > 700)
            {
                _checkPending = false;
                if (!SidePanel.UnitBuildExpanded) { if (_good != _lastMethod) Plugin.L.LogInfo("건설 메뉴 접기 성공 방법 기억: " + _lastMethod); _good = _lastMethod; _tries = 0; }
                else if (_tries < 3) Schedule(frame, 1, "재시도");
                else { _tries = 0; Plugin.L.LogWarning("건설 메뉴 접기 3번 실패"); }
            }
        }
        static int _good = -1, _lastMethod, _keyUpAt = -1; static long _sentMs; static bool _checkPending;
        static void Schedule(int frame, int delay, string why)
        {
            _collapseAt = frame + delay;
            Plugin.L.LogInfo("건설 메뉴 자동 접기 예정: " + why);
        }
    }

    // 게임 코드에서 '건설 메뉴 표시' 관련 클래스를 찾아 기록하고, 접을 때 사용
    static unsafe class BuildMenuApi
    {
        static readonly List<(IntPtr klass, IntPtr get, IntPtr set)> _targets = new();
        static bool _scanned;

        public static void Scan()
        {
            if (_scanned) return; _scanned = true;
            var sb = new StringBuilder();
            var keys = new[] { "BuildMenu", "TitleBlock", "Fold", "IsOpen" };
            foreach (var img in Il2Cpp.Images)
            {
                ulong cnt = (ulong)Il2Cpp.il2cpp_image_get_class_count(img);
                for (ulong i = 0; i < cnt; i++)
                {
                    var k = Il2Cpp.il2cpp_image_get_class(img, (UIntPtr)i);
                    var cname = Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_class_get_name(k)) ?? "";
                    IntPtr it = IntPtr.Zero, m; var hits = new List<string>(); IntPtr get = IntPtr.Zero, set = IntPtr.Zero;
                    while ((m = Il2Cpp.il2cpp_class_get_methods(k, ref it)) != IntPtr.Zero)
                    {
                        var mn = Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_method_get_name(m)) ?? "";
                        foreach (var key in keys) if (mn.Contains(key)) { hits.Add($"{mn}({Il2Cpp.il2cpp_method_get_param_count(m)})"); break; }
                        if (mn == "get_BuildMenuVisible" && Il2Cpp.il2cpp_method_get_param_count(m) == 0) get = m;
                        if (mn == "set_BuildMenuVisible" && Il2Cpp.il2cpp_method_get_param_count(m) == 1) set = m;
                    }
                    bool nameHit = cname.Contains("TitleBlock") || cname.Contains("BuildModule") || cname.Contains("BuildMenu");
                    if (hits.Count == 0 && !nameHit) continue;
                    var ns = Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_class_get_namespace(k));
                    bool comp = IsComponent(k);
                    sb.AppendLine($"{ns}.{cname} : {ParentChain(k)} component={comp}");
                    foreach (var h in hits) sb.AppendLine("    " + h);
                    if (get != IntPtr.Zero && set != IntPtr.Zero && comp) _targets.Add((k, get, set));
                }
            }
            File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "buildmenu_dump.txt"), sb.ToString(), Encoding.UTF8);
            Plugin.L.LogInfo($"건설 메뉴 관련 클래스 기록: buildmenu_dump.txt, 직접 접기 가능 대상 {_targets.Count}개");
        }
        static bool IsComponent(IntPtr k)
        {
            for (var p = k; p != IntPtr.Zero; p = Il2Cpp.il2cpp_class_get_parent(p))
                if (Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_class_get_name(p)) == "Component") return true;
            return false;
        }
        static string ParentChain(IntPtr k)
        {
            var l = new List<string>();
            for (var p = Il2Cpp.il2cpp_class_get_parent(k); p != IntPtr.Zero && l.Count < 6; p = Il2Cpp.il2cpp_class_get_parent(p)) l.Add(Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_class_get_name(p)));
            return string.Join(" > ", l);
        }

        // 건설 메뉴 제목줄의 접기(▼) 버튼을 마우스로 누른 것처럼 처리
        static bool _compsLogged;
        public static bool ClickUnfold(IntPtr build)
        {
            if (build == IntPtr.Zero) return false;
            var btn = U.FindChild(build, "GenericTitleBlockToggle/UnfoldButtonContainer");
            if (btn == IntPtr.Zero) btn = U.FindChild(build, "GenericTitleBlockToggle");
            if (btn == IntPtr.Zero) return false;
            var arr = Comps(btn, true);
            var esCls = Il2Cpp.Class("UnityEngine.EventSystems", "EventSystem");
            var es = Il2Cpp.Invoke(Il2Cpp.Method(esCls, "get_current", 0), IntPtr.Zero);
            var pedCls = Il2Cpp.Class("UnityEngine.EventSystems", "PointerEventData");
            if (es == IntPtr.Zero || pedCls == IntPtr.Zero || arr == IntPtr.Zero) { Once("click", $"접기 버튼 클릭 불가: 구성요소={arr != IntPtr.Zero} 이벤트시스템={es != IntPtr.Zero}"); return false; }
            var ped = Il2Cpp.il2cpp_object_new(pedCls);
            Il2Cpp.Invoke(Il2Cpp.Method(pedCls, ".ctor", 1), ped, es);
            int n = Il2Cpp.ArrayLength(arr); bool clicked = false; var names = new List<string>();
            for (int i = 0; i < n && !clicked; i++)
            {
                var c = Il2Cpp.ArrayGet(arr, i); if (c == IntPtr.Zero) continue;
                var k = Il2Cpp.il2cpp_object_get_class(c);
                names.Add(Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_class_get_name(k)));
                var m = Il2Cpp.Method(k, "OnPointerClick", 1);
                if (m == IntPtr.Zero) continue;
                try { Il2Cpp.Invoke(m, c, ped); clicked = true; } catch (Exception e) { Plugin.L.LogWarning("접기 버튼 클릭 실패: " + e.Message); }
            }
            if (!_compsLogged) { _compsLogged = true; Plugin.L.LogInfo("접기 버튼 구성요소: " + string.Join(", ", names)); }
            return clicked;
        }

        // 메뉴 제목줄(GenericTitleBlockToggle)의 Button.onClick 을 실행 = 사용자가 제목줄을 클릭한 것과 같음
        public static bool ClickTitle(IntPtr menu)
        {
            var title = U.FindChild(menu, "GenericTitleBlockToggle");
            if (title == IntPtr.Zero) { Once("notitle" + U.Name(menu), "제목줄 없음: " + U.Name(menu)); return false; }
            var comps = new List<IntPtr>(); Collect(title, 0, 4, comps);
            foreach (var c in comps)
            {
                var k = Il2Cpp.il2cpp_object_get_class(c);
                if (Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_class_get_name(k)) != "Button") continue;
                try
                {
                    var ev = Il2Cpp.Invoke(Il2Cpp.Method(k, "get_onClick", 0), c);
                    if (ev == IntPtr.Zero) continue;
                    var inv = Il2Cpp.Method(Il2Cpp.il2cpp_object_get_class(ev), "Invoke", 0);
                    if (inv == IntPtr.Zero) continue;
                    Il2Cpp.Invoke(inv, ev);
                    Plugin.L.LogInfo("제목줄 버튼 실행: " + U.Name(menu));
                    return true;
                }
                catch (Exception e) { Plugin.L.LogWarning("제목줄 버튼 실행 실패: " + e.Message); }
            }
            Once("nobtn" + U.Name(menu), "제목줄 버튼 없음: " + U.Name(menu));
            return false;
        }

        static readonly HashSet<string> _once = new();
        static void Once(string key, string msg) { if (_once.Add(key)) Plugin.L.LogInfo(msg); }

        // 오브젝트의 MonoBehaviour 구성요소 배열 (children=true 면 자식 포함)
        static IntPtr Comps(IntPtr tr, bool children)
        {
            var comp = Il2Cpp.Class("UnityEngine", "Component");
            var mb = Il2Cpp.Class("UnityEngine", "MonoBehaviour");
            if (comp == IntPtr.Zero || mb == IntPtr.Zero || tr == IntPtr.Zero) return IntPtr.Zero;
            var type = Il2Cpp.il2cpp_type_get_object(Il2Cpp.il2cpp_class_get_type(mb));
            foreach (var name in children ? new[] { "GetComponentsInChildren", "GetComponents" } : new[] { "GetComponents" })
            {
                var m = Il2Cpp.MethodByParam(comp, name, "System.Type");
                if (m == IntPtr.Zero) continue;
                try { var r = Il2Cpp.Invoke(m, tr, type); if (r != IntPtr.Zero) return r; } catch { }
            }
            Once("comps" + children, $"구성요소 목록을 가져올 수 없음(children={children})");
            return IntPtr.Zero;
        }

        // 화면 구성요소에서 출발해 참조를 따라가며(최대 3단계) 건설 메뉴의 뷰모델을 찾아 직접 접음
        //  - UnfoldButtonContainerViewModel.IsOpen = false (메뉴 자체의 펼침 버튼)
        //  - 없으면 SelectedEntityContextMenuViewModel.ToggleBuildMenu / ToggleFactionBuildMenu
        static bool _vmWritten;
        public static bool ViaViewModel(IntPtr ecm, IntPtr build, bool faction)
        {
            if (ecm == IntPtr.Zero || build == IntPtr.Zero) return false;
            var sb = new StringBuilder();
            IntPtr unfold = IntPtr.Zero, ctx = IntPtr.Zero;
            var visited = new HashSet<IntPtr>();
            int budget = 4000;
            // 메뉴 쪽 구성요소 먼저(그 메뉴의 펼침 버튼을 찾기 위해), 그다음 상황 메뉴와 HUD 전체
            var local = new List<IntPtr>(); Collect(build, 0, 4, local);
            var global = new List<IntPtr>(); Collect(ecm, 0, 0, global); var hud = U.Parent(ecm); if (hud != IntPtr.Zero) Collect(hud, 0, 0, global);
            foreach (var c in local) Walk(c, 0, visited, ref budget, ref unfold, ref ctx, true, sb, "메뉴");
            if (unfold == IntPtr.Zero) foreach (var c in global) Walk(c, 0, visited, ref budget, ref unfold, ref ctx, false, sb, "상황");
            if (ctx == IntPtr.Zero) foreach (var c in global) Walk(c, 0, visited, ref budget, ref unfold, ref ctx, false, sb, "상황");
            if (!_vmWritten)
            {
                _vmWritten = true;
                try { File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "buildmenu_viewmodels.txt"), sb.ToString(), Encoding.UTF8); } catch { }
                Plugin.L.LogInfo($"건설 메뉴 뷰모델 찾기: 펼침버튼={unfold != IntPtr.Zero} 상황메뉴={ctx != IntPtr.Zero} 조사 {visited.Count}개");
            }
            if (ctx != IntPtr.Zero)
            {
                var tm = Il2Cpp.Method(Il2Cpp.il2cpp_object_get_class(ctx), faction ? "ToggleFactionBuildMenu" : "ToggleBuildMenu", 0);
                if (tm != IntPtr.Zero) { try { Il2Cpp.Invoke(tm, ctx); return true; } catch (Exception e) { Plugin.L.LogWarning("건설 메뉴 토글 실패: " + e.Message); } }
            }
            if (unfold != IntPtr.Zero)
            {
                var k = Il2Cpp.il2cpp_object_get_class(unfold);
                try
                {
                    var r = Il2Cpp.Invoke(Il2Cpp.Method(k, "get_IsOpen", 0), unfold);
                    if (r != IntPtr.Zero && *(byte*)Il2Cpp.il2cpp_object_unbox(r) != 0) { byte f = 0; Il2Cpp.Invoke(Il2Cpp.Method(k, "set_IsOpen", 1), unfold, (IntPtr)(&f)); return true; }
                }
                catch (Exception e) { Plugin.L.LogWarning("펼침 값 변경 실패: " + e.Message); }
            }
            if (ctx != IntPtr.Zero)
            {
                var m = Il2Cpp.Method(Il2Cpp.il2cpp_object_get_class(ctx), faction ? "ToggleFactionBuildMenu" : "ToggleBuildMenu", 0);
                if (m != IntPtr.Zero) { try { Il2Cpp.Invoke(m, ctx); return true; } catch (Exception e) { Plugin.L.LogWarning("건설 메뉴 토글 실패: " + e.Message); } }
            }
            return false;
        }

        // tr 과 자식들(depth 까지)의 MonoBehaviour 구성요소 모으기
        static void Collect(IntPtr tr, int d, int maxD, List<IntPtr> outList)
        {
            if (tr == IntPtr.Zero || outList.Count > 300) return;
            var arr = Comps(tr, false);
            int n = Il2Cpp.ArrayLength(arr);
            for (int i = 0; i < n; i++) { var c = Il2Cpp.ArrayGet(arr, i); if (c != IntPtr.Zero) outList.Add(c); }
            if (d >= maxD) return;
            int cn = U.ChildCount(tr);
            for (int i = 0; i < cn && i < 40; i++) Collect(U.Child(tr, i), d + 1, maxD, outList);
        }

        static void Walk(IntPtr o, int depth, HashSet<IntPtr> visited, ref int budget, ref IntPtr unfold, ref IntPtr ctx, bool wantUnfold, StringBuilder sb, string tag)
        {
            if (o == IntPtr.Zero || budget-- <= 0 || !visited.Add(o)) return;
            var ok = Il2Cpp.il2cpp_object_get_class(o);
            if (ok == IntPtr.Zero) return;
            var cn = Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_class_get_name(ok)) ?? "";
            if (cn == "UnfoldButtonContainerViewModel") { sb.AppendLine($"[{tag}] {new string(' ', depth * 2)}{cn}"); if (wantUnfold && unfold == IntPtr.Zero) unfold = o; return; }
            if (cn == "SelectedEntityContextMenuViewModel") { sb.AppendLine($"[{tag}] {new string(' ', depth * 2)}{cn}"); if (ctx == IntPtr.Zero) ctx = o; }
            if (depth >= 3 || cn == "String" || cn.EndsWith("[]")) return;
            if (depth <= 1) sb.AppendLine($"[{tag}] {new string(' ', depth * 2)}{cn}");
            for (var k = ok; k != IntPtr.Zero; k = Il2Cpp.il2cpp_class_get_parent(k))
            {
                var kn = Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_class_get_name(k));
                if (kn == "MonoBehaviour" || kn == "Object" && k != ok) break;   // 유니티 기본 클래스 필드는 건너뜀
                IntPtr it = IntPtr.Zero, f;
                while ((f = Il2Cpp.il2cpp_class_get_fields(k, ref it)) != IntPtr.Zero)
                {
                    if ((Il2Cpp.il2cpp_field_get_flags(f) & 0x10) != 0) continue;   // 정적
                    var ft = Il2Cpp.il2cpp_field_get_type(f);
                    var ftn = Marshal.PtrToStringUTF8(Il2Cpp.il2cpp_type_get_name(ft)) ?? "*";
                    if (ftn.EndsWith("*") || ftn.EndsWith("&")) continue;              // 포인터 필드는 읽지 않음
                    var fk = Il2Cpp.il2cpp_class_from_type(ft);
                    if (fk == IntPtr.Zero || Il2Cpp.il2cpp_class_is_valuetype(fk)) continue;
                    int off = Il2Cpp.il2cpp_field_get_offset(f);
                    if (off < 16) continue;
                    var v = *(IntPtr*)((byte*)o + off);
                    if (v != IntPtr.Zero) Walk(v, depth + 1, visited, ref budget, ref unfold, ref ctx, wantUnfold, sb, tag);
                }
            }
        }

        public static int Collapse()
        {
            int changed = 0;
            foreach (var (k, get, set) in _targets)
            {
                var arr = U.FindAllOfClass(k);
                int n = Il2Cpp.ArrayLength(arr);
                for (int i = 0; i < n; i++)
                {
                    var o = Il2Cpp.ArrayGet(arr, i);
                    if (o == IntPtr.Zero) continue;
                    var r = Il2Cpp.Invoke(get, o);
                    if (r == IntPtr.Zero || *(byte*)Il2Cpp.il2cpp_object_unbox(r) == 0) continue;
                    byte f = 0; Il2Cpp.Invoke(set, o, (IntPtr)(&f)); changed++;
                }
            }
            return changed;
        }
    }

    // 깜빡임 진단: 같은 대상의 크기를 매 프레임 바꾸고 있으면(게임과 서로 되돌리는 중) 로그로 알림
    static class Diag
    {
        static readonly Dictionary<string, int> _n = new();
        public static void Hit(string what) { if (FrameHook.Pre) return; _n.TryGetValue(what, out var v); _n[what] = v + 1; }
        public static void Report(int frame)
        {
            if (frame % 600 != 0) return;
            foreach (var kv in _n) if (kv.Value > 30) Plugin.L.LogWarning($"진단: {kv.Key} 를 10초에 {kv.Value}번 다시 맞춤 (깜빡임 원인 가능)");
            _n.Clear();
        }
    }

    // Ctrl+F10: 활성 RectTransform 전체를 파일로 저장
    static unsafe class UiDump
    {
        public static void Run()
        {
            var path = Path.Combine(Paths.BepInExRootPath, $"ui_dump_{DateTime.Now:HHmmss}.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"# UI dump {DateTime.Now:s}  screen={U.ScreenW()}x{U.ScreenH()}");
            var arr = U.FindAll("UnityEngine", "RectTransform");
            int n = Il2Cpp.ArrayLength(arr);
            sb.AppendLine($"# RectTransform count={n}");
            for (int i = 0; i < n; i++)
            {
                var rt = Il2Cpp.ArrayGet(arr, i);
                if (rt == IntPtr.Zero) continue;
                var c = U.WorldCorners(rt);
                string box = c == null ? "?" : $"x={c[0].x:0},{c[2].x:0} y={c[0].y:0},{c[2].y:0}";
                sb.AppendLine($"{U.PathOf(rt)}\t{box}");
            }
            sb.AppendLine("# ---- HUD 트리 (비활성 포함) : 경로  상자  active=자신/계층  alpha=CanvasGroup  scale");
            var root = U.FindTransform("WindowContainer/InGameHud");
            if (root != IntPtr.Zero) Tree(sb, root, U.PathOf(root), 0);
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            Plugin.L.LogInfo($"UI 구조 저장: {path} ({n}개)");
        }
        static void Tree(StringBuilder sb, IntPtr tr, string path, int depth)
        {
            if (depth > 14) return;
            var c = U.WorldCorners(tr);
            string box = c == null ? "?" : $"x={c[0].x:0},{c[2].x:0} y={c[0].y:0},{c[2].y:0}";
            string alpha = "";
            try { var cg = U.GetComponent(tr, "UnityEngine", "CanvasGroup"); if (cg != IntPtr.Zero) alpha = $" alpha={U.CanvasAlpha(cg):0.##}"; } catch { }
            var sc = U.GetVec3(tr, "get_localScale");
            sb.AppendLine($"{path}\t{box}\tactive={(U.ActiveSelf(tr) ? 1 : 0)}/{(U.ActiveInHierarchy(tr) ? 1 : 0)}{alpha} scale={sc.x:0.##}");
            int n = U.ChildCount(tr);
            for (int i = 0; i < n; i++) { var ch = U.Child(tr, i); if (ch != IntPtr.Zero) Tree(sb, ch, path + "/" + U.Name(ch), depth + 1); }
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct V3 { public float x, y, z; }

    // Unity API 를 il2cpp 로 호출하는 작은 도우미
    static unsafe class U
    {
        static readonly Dictionary<string, IntPtr> _m = new();
        static IntPtr M(string ns, string cls, string name, int argc)
        {
            var key = $"{ns}.{cls}::{name}/{argc}";
            if (_m.TryGetValue(key, out var v)) return v;
            var k = Il2Cpp.Class(ns, cls);
            v = k == IntPtr.Zero ? IntPtr.Zero : Il2Cpp.Method(k, name, argc);
            if (v == IntPtr.Zero) Plugin.L.LogWarning("메서드 없음: " + key);
            _m[key] = v; return v;
        }

        public static IntPtr FindTransform(string path)
        {
            var go = Il2Cpp.Invoke(M("UnityEngine", "GameObject", "Find", 1), IntPtr.Zero, Il2Cpp.Str(path));
            if (go == IntPtr.Zero) return IntPtr.Zero;
            return Il2Cpp.Invoke(M("UnityEngine", "GameObject", "get_transform", 0), go);
        }

        public static bool Alive(IntPtr obj)
        {
            if (obj == IntPtr.Zero) return false;
            var r = Il2Cpp.Invoke(M("UnityEngine", "Object", "op_Implicit", 1), IntPtr.Zero, obj);
            return r != IntPtr.Zero && *(byte*)Il2Cpp.il2cpp_object_unbox(r) != 0;
        }
        public static IntPtr Parent(IntPtr tr) => Il2Cpp.Invoke(M("UnityEngine", "Transform", "get_parent", 0), tr);
        public static void SetParent(IntPtr tr, IntPtr parent)
        {
            byte keepWorld = 1;
            Il2Cpp.Invoke(M("UnityEngine", "Transform", "SetParent", 2), tr, parent, (IntPtr)(&keepWorld));
        }

        public static bool ActiveInHierarchy(IntPtr tr)
        {
            var go = Il2Cpp.Invoke(M("UnityEngine", "Component", "get_gameObject", 0), tr);
            if (go == IntPtr.Zero) return false;
            var r = Il2Cpp.Invoke(M("UnityEngine", "GameObject", "get_activeInHierarchy", 0), go);
            return r != IntPtr.Zero && *(byte*)Il2Cpp.il2cpp_object_unbox(r) != 0;
        }

        public static V3 GetVec3(IntPtr obj, string getter)
        {
            var r = Il2Cpp.Invoke(M("UnityEngine", "Transform", getter, 0), obj);
            return r == IntPtr.Zero ? default : *(V3*)Il2Cpp.il2cpp_object_unbox(r);
        }
        public static void SetVec3(IntPtr obj, string setter, V3 v)
        {
            Il2Cpp.InvokeRaw(M("UnityEngine", "Transform", setter, 1), obj, (IntPtr)(&v));
        }

        static IntPtr _v3Class;
        public static V3[] WorldCorners(IntPtr rt)
        {
            var m = M("UnityEngine", "RectTransform", "GetWorldCorners", 1);
            if (m == IntPtr.Zero) return null;
            if (_v3Class == IntPtr.Zero) _v3Class = Il2Cpp.Class("UnityEngine", "Vector3");
            var arr = Il2Cpp.il2cpp_array_new(_v3Class, (UIntPtr)4);
            Il2Cpp.Invoke(m, rt, arr);
            var res = new V3[4];
            var data = (V3*)((byte*)arr + Il2Cpp.ArrayDataOffset);
            for (int i = 0; i < 4; i++) res[i] = data[i];
            return res;
        }

        public static string Name(IntPtr obj)
        {
            return Il2Cpp.ReadStr(Il2Cpp.Invoke(M("UnityEngine", "Object", "get_name", 0), obj));
        }
        public static string PathOf(IntPtr tr)
        {
            var parts = new List<string>();
            var cur = tr; int guard = 0;
            while (cur != IntPtr.Zero && guard++ < 40)
            {
                parts.Add(Name(cur));
                cur = Il2Cpp.Invoke(M("UnityEngine", "Transform", "get_parent", 0), cur);
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        public static IntPtr FindAll(string ns, string cls)
        {
            var type = Il2Cpp.il2cpp_type_get_object(Il2Cpp.il2cpp_class_get_type(Il2Cpp.Class(ns, cls)));
            var m = M("UnityEngine", "Object", "FindObjectsOfType", 1);
            if (m != IntPtr.Zero) return Il2Cpp.Invoke(m, IntPtr.Zero, type);
            var m2 = M("UnityEngine", "Object", "FindObjectsByType", 2);
            int sortNone = 0;
            return Il2Cpp.InvokeRaw2(m2, IntPtr.Zero, type, (IntPtr)(&sortNone));
        }

        public static int ChildCount(IntPtr tr) { var r = Il2Cpp.Invoke(M("UnityEngine", "Transform", "get_childCount", 0), tr); return r == IntPtr.Zero ? 0 : *(int*)Il2Cpp.il2cpp_object_unbox(r); }
        public static IntPtr Child(IntPtr tr, int i) => Il2Cpp.Invoke(M("UnityEngine", "Transform", "GetChild", 1), tr, (IntPtr)(&i));
        public static IntPtr FindChild(IntPtr tr, string rel) => Il2Cpp.Invoke(M("UnityEngine", "Transform", "Find", 1), tr, Il2Cpp.Str(rel));

        public struct RectF { public float x, y, w, h; }
        public static RectF Rect(IntPtr rt) { var r = Il2Cpp.Invoke(M("UnityEngine", "RectTransform", "get_rect", 0), rt); return r == IntPtr.Zero ? default : *(RectF*)Il2Cpp.il2cpp_object_unbox(r); }
        public static void SetSize(IntPtr rt, int axis, float size) => Il2Cpp.Invoke(M("UnityEngine", "RectTransform", "SetSizeWithCurrentAnchors", 2), rt, (IntPtr)(&axis), (IntPtr)(&size));
        public static void MarkLayout(IntPtr rt) => Il2Cpp.Invoke(M("UnityEngine.UI", "LayoutRebuilder", "MarkLayoutForRebuild", 1), IntPtr.Zero, rt);

        static IntPtr _getComp;
        public static IntPtr GetComponent(IntPtr comp, string ns, string cls)
        {
            if (_getComp == IntPtr.Zero) _getComp = Il2Cpp.MethodByParam(Il2Cpp.Class("UnityEngine", "Component"), "GetComponent", "System.Type");
            var k = Il2Cpp.Class(ns, cls);
            if (_getComp == IntPtr.Zero || k == IntPtr.Zero) return IntPtr.Zero;
            var type = Il2Cpp.il2cpp_type_get_object(Il2Cpp.il2cpp_class_get_type(k));
            return Il2Cpp.Invoke(_getComp, comp, type);
        }
        public static void SetBehaviourEnabled(IntPtr comp, string ns, string cls, bool on)
        {
            var b = GetComponent(comp, ns, cls);
            if (b == IntPtr.Zero || !Alive(b)) return;
            byte v = (byte)(on ? 1 : 0);
            Il2Cpp.Invoke(M("UnityEngine", "Behaviour", "set_enabled", 1), b, (IntPtr)(&v));
            Plugin.L.LogInfo($"{cls} {(on ? "켬" : "끔")}: {PathOf(comp)}");
        }

        public static bool ActiveSelf(IntPtr tr)
        {
            var go = Il2Cpp.Invoke(M("UnityEngine", "Component", "get_gameObject", 0), tr);
            if (go == IntPtr.Zero) return false;
            var r = Il2Cpp.Invoke(M("UnityEngine", "GameObject", "get_activeSelf", 0), go);
            return r != IntPtr.Zero && *(byte*)Il2Cpp.il2cpp_object_unbox(r) != 0;
        }
        static IntPtr _cullInst, _cullM; static bool _cullTried;
        public static void Recull()
        {
            if (!_cullTried)
            {
                _cullTried = true;
                var k = Il2Cpp.Class("UnityEngine.UI", "ClipperRegistry");
                _cullInst = Il2Cpp.Invoke(Il2Cpp.Method(k, "get_instance", 0), IntPtr.Zero);
                _cullM = Il2Cpp.Method(k, "Cull", 0);
                Plugin.L.LogInfo($"마스크 다시 계산 준비: {_cullInst != IntPtr.Zero && _cullM != IntPtr.Zero}");
            }
            if (_cullInst != IntPtr.Zero && _cullM != IntPtr.Zero) Il2Cpp.Invoke(_cullM, _cullInst);
        }
        public static IntPtr FindAllOfClass(IntPtr k)
        {
            var type = Il2Cpp.il2cpp_type_get_object(Il2Cpp.il2cpp_class_get_type(k));
            var m = M("UnityEngine", "Object", "FindObjectsOfType", 1);
            return m == IntPtr.Zero ? IntPtr.Zero : Il2Cpp.Invoke(m, IntPtr.Zero, type);
        }
        public static IntPtr FindAllAssets(string ns, string cls)
        {
            var k = Il2Cpp.Class(ns, cls);
            if (k == IntPtr.Zero) return IntPtr.Zero;
            var type = Il2Cpp.il2cpp_type_get_object(Il2Cpp.il2cpp_class_get_type(k));
            return Il2Cpp.Invoke(M("UnityEngine", "Resources", "FindObjectsOfTypeAll", 1), IntPtr.Zero, type);
        }
        public static IntPtr TransformOf(IntPtr comp) => Il2Cpp.Invoke(M("UnityEngine", "Component", "get_transform", 0), comp);
        public static bool ToggleOn(IntPtr tg) { var r = Il2Cpp.Invoke(M("UnityEngine.UI", "Toggle", "get_isOn", 0), tg); return r != IntPtr.Zero && *(byte*)Il2Cpp.il2cpp_object_unbox(r) != 0; }
        public static void SetToggle(IntPtr tg, bool on) { byte b = on ? (byte)1 : (byte)0; Il2Cpp.Invoke(M("UnityEngine.UI", "Toggle", "set_isOn", 1), tg, (IntPtr)(&b)); }
        public static string TmpText(IntPtr tr)
        {
            var c = GetComponent(tr, "TMPro", "TextMeshProUGUI");
            return c == IntPtr.Zero ? "" : Il2Cpp.ReadStr(Il2Cpp.Invoke(M("TMPro", "TMP_Text", "get_text", 0), c)) ?? "";
        }
        public static string AssetJson(IntPtr asset) => Il2Cpp.ReadStr(Il2Cpp.Invoke(M("UnityEngine.InputSystem", "InputActionAsset", "ToJson", 0), asset));
        public static IntPtr FindAction(IntPtr asset, string name)
        {
            byte no = 0;
            return Il2Cpp.Invoke(M("UnityEngine.InputSystem", "InputActionAsset", "FindAction", 2), asset, Il2Cpp.Str(name), (IntPtr)(&no));
        }
        static bool Bool(IntPtr r) => r != IntPtr.Zero && *(byte*)Il2Cpp.il2cpp_object_unbox(r) != 0;
        public static bool ActionEnabled(IntPtr act) => Bool(Il2Cpp.Invoke(M("UnityEngine.InputSystem", "InputAction", "get_enabled", 0), act));
        public static void ActionCall(IntPtr act, string m) => Il2Cpp.Invoke(M("UnityEngine.InputSystem", "InputAction", m, 0), act);
        public static IntPtr ActionMap(IntPtr act) => Il2Cpp.Invoke(M("UnityEngine.InputSystem", "InputAction", "get_actionMap", 0), act);
        public static bool MapEnabled(IntPtr map) => Bool(Il2Cpp.Invoke(M("UnityEngine.InputSystem", "InputActionMap", "get_enabled", 0), map));

        static readonly HashSet<IntPtr> _ignored = new();
        public static void IgnoreLayout(IntPtr tr)
        {
            if (_ignored.Contains(tr)) return;
            _ignored.Add(tr);
            try
            {
                var le = GetComponent(tr, "UnityEngine.UI", "LayoutElement");
                if (le == IntPtr.Zero)
                {
                    var go = Il2Cpp.Invoke(M("UnityEngine", "Component", "get_gameObject", 0), tr);
                    var add = Il2Cpp.MethodByParam(Il2Cpp.Class("UnityEngine", "GameObject"), "AddComponent", "System.Type");
                    var k = Il2Cpp.Class("UnityEngine.UI", "LayoutElement");
                    if (go == IntPtr.Zero || add == IntPtr.Zero || k == IntPtr.Zero) return;
                    le = Il2Cpp.Invoke(add, go, Il2Cpp.il2cpp_type_get_object(Il2Cpp.il2cpp_class_get_type(k)));
                }
                byte on = 1;
                if (le != IntPtr.Zero) Il2Cpp.Invoke(M("UnityEngine.UI", "LayoutElement", "set_ignoreLayout", 1), le, (IntPtr)(&on));
            }
            catch (Exception e) { Plugin.L.LogWarning("ignoreLayout 실패: " + e.Message); }
        }
        public static void MoveTo(IntPtr tr, float left, float bottom)
        {
            var c = WorldCorners(tr);
            if (c == null) return;
            float dx = left - c[0].x, dy = bottom - c[0].y;
            if (Math.Abs(dx) < 0.3f && Math.Abs(dy) < 0.3f) return;
            Diag.Hit("위치:" + Name(tr)); var q = GetVec3(tr, "get_position"); q.x += dx; q.y += dy; SetVec3(tr, "set_position", q);
        }
        public static void ShowCanvasGroup(IntPtr cg)
        {
            if (CanvasAlpha(cg) < 0.99f) { float a = 1; Il2Cpp.Invoke(M("UnityEngine", "CanvasGroup", "set_alpha", 1), cg, (IntPtr)(&a)); }
            byte t = 1;
            Il2Cpp.Invoke(M("UnityEngine", "CanvasGroup", "set_interactable", 1), cg, (IntPtr)(&t));
            Il2Cpp.Invoke(M("UnityEngine", "CanvasGroup", "set_blocksRaycasts", 1), cg, (IntPtr)(&t));
        }
        public static void HideCanvasGroup(IntPtr cg)
        {
            if (CanvasAlpha(cg) > 0.01f) { float a = 0; Il2Cpp.Invoke(M("UnityEngine", "CanvasGroup", "set_alpha", 1), cg, (IntPtr)(&a)); }
            byte f = 0;
            Il2Cpp.Invoke(M("UnityEngine", "CanvasGroup", "set_interactable", 1), cg, (IntPtr)(&f));
            Il2Cpp.Invoke(M("UnityEngine", "CanvasGroup", "set_blocksRaycasts", 1), cg, (IntPtr)(&f));
        }
        public static float CanvasAlpha(IntPtr cg) { var r = Il2Cpp.Invoke(M("UnityEngine", "CanvasGroup", "get_alpha", 0), cg); return r == IntPtr.Zero ? -1 : *(float*)Il2Cpp.il2cpp_object_unbox(r); }

        public static int ScreenW()
        { var r = Il2Cpp.Invoke(M("UnityEngine", "Screen", "get_width", 0), IntPtr.Zero); return r == IntPtr.Zero ? 0 : *(int*)Il2Cpp.il2cpp_object_unbox(r); }
        public static int ScreenH() { var r = Il2Cpp.Invoke(M("UnityEngine", "Screen", "get_height", 0), IntPtr.Zero); return r == IntPtr.Zero ? 0 : *(int*)Il2Cpp.il2cpp_object_unbox(r); }
    }

    static unsafe class Il2Cpp
    {
        const string GA = "GameAssembly";
        [DllImport(GA)] public static extern IntPtr il2cpp_domain_get();
        [DllImport(GA)] public static extern IntPtr il2cpp_domain_get_assemblies(IntPtr domain, ref UIntPtr size);
        [DllImport(GA)] public static extern IntPtr il2cpp_assembly_get_image(IntPtr asm);
        [DllImport(GA)] public static extern IntPtr il2cpp_image_get_name(IntPtr img);
        [DllImport(GA)] public static extern UIntPtr il2cpp_image_get_class_count(IntPtr img);
        [DllImport(GA)] public static extern IntPtr il2cpp_image_get_class(IntPtr img, UIntPtr idx);
        [DllImport(GA)] public static extern IntPtr il2cpp_class_get_name(IntPtr k);
        [DllImport(GA)] public static extern IntPtr il2cpp_class_get_namespace(IntPtr k);
        [DllImport(GA)] public static extern IntPtr il2cpp_class_get_methods(IntPtr k, ref IntPtr iter);
        [DllImport(GA)] public static extern IntPtr il2cpp_class_get_fields(IntPtr k, ref IntPtr iter);
        [DllImport(GA)] public static extern IntPtr il2cpp_class_get_parent(IntPtr k);
        [DllImport(GA)] public static extern IntPtr il2cpp_field_get_name(IntPtr f);
        [DllImport(GA)] public static extern int il2cpp_field_get_offset(IntPtr f);
        [DllImport(GA)] public static extern IntPtr il2cpp_field_get_type(IntPtr f);
        [DllImport(GA)] public static extern IntPtr il2cpp_type_get_name(IntPtr t);
        [DllImport(GA)] public static extern IntPtr il2cpp_method_get_name(IntPtr m);
        [DllImport(GA)] public static extern uint il2cpp_method_get_param_count(IntPtr m);
        [DllImport(GA)] public static extern IntPtr il2cpp_class_from_name(IntPtr img, [MarshalAs(UnmanagedType.LPUTF8Str)] string ns, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport(GA)] public static extern IntPtr il2cpp_class_get_method_from_name(IntPtr k, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int argc);
        [DllImport(GA)] public static extern IntPtr il2cpp_runtime_invoke(IntPtr m, IntPtr obj, IntPtr* args, ref IntPtr exc);
        [DllImport(GA)] public static extern IntPtr il2cpp_class_get_type(IntPtr k);
        [DllImport(GA)] public static extern IntPtr il2cpp_type_get_object(IntPtr t);
        [DllImport(GA)] public static extern IntPtr il2cpp_string_new([MarshalAs(UnmanagedType.LPUTF8Str)] string s);
        [DllImport(GA)] public static extern IntPtr il2cpp_object_unbox(IntPtr o);
        [DllImport(GA)] public static extern IntPtr il2cpp_array_new(IntPtr elemClass, UIntPtr len);
        [DllImport(GA)] public static extern IntPtr il2cpp_object_get_class(IntPtr o);
        [DllImport(GA)] public static extern IntPtr il2cpp_object_new(IntPtr k);
        [DllImport(GA)] public static extern int il2cpp_field_get_flags(IntPtr f);
        [DllImport(GA)] public static extern IntPtr il2cpp_class_from_type(IntPtr t);
        [DllImport(GA)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool il2cpp_class_is_valuetype(IntPtr k);

        public const int ArrayDataOffset = 32; // klass, monitor, bounds, max_length
        static List<IntPtr> _images;
        public static List<IntPtr> Images => _images;

        [DllImport(GA)] public static extern IntPtr il2cpp_thread_attach(IntPtr domain);
        public static bool Ready()
        {
            var d = il2cpp_domain_get(); if (d == IntPtr.Zero) return false;
            UIntPtr n = UIntPtr.Zero; il2cpp_domain_get_assemblies(d, ref n); return (ulong)n > 10;
        }
        public static void Init()
        {
            _images = new List<IntPtr>();
            UIntPtr n = UIntPtr.Zero;
            il2cpp_thread_attach(il2cpp_domain_get());
            var asms = il2cpp_domain_get_assemblies(il2cpp_domain_get(), ref n);
            for (ulong i = 0; i < (ulong)n; i++) _images.Add(il2cpp_assembly_get_image(((IntPtr*)asms)[i]));
            Plugin.L.LogInfo($"il2cpp 어셈블리 {_images.Count}개");
        }

        static readonly Dictionary<string, IntPtr> _classes = new();
        public static IntPtr Class(string ns, string name)
        {
            var key = ns + "." + name;
            if (_classes.TryGetValue(key, out var k)) return k;
            k = IntPtr.Zero;
            foreach (var img in _images) { k = il2cpp_class_from_name(img, ns, name); if (k != IntPtr.Zero) break; }
            _classes[key] = k; return k;
        }

        [DllImport(GA)] public static extern IntPtr il2cpp_method_get_param(IntPtr m, uint index);
        public static IntPtr MethodByParam(IntPtr klass, string name, string paramType)
        {
            for (var k = klass; k != IntPtr.Zero; k = il2cpp_class_get_parent(k))
            {
                IntPtr it = IntPtr.Zero, m;
                while ((m = il2cpp_class_get_methods(k, ref it)) != IntPtr.Zero)
                {
                    if (Marshal.PtrToStringUTF8(il2cpp_method_get_name(m)) != name || il2cpp_method_get_param_count(m) != 1) continue;
                    if (Marshal.PtrToStringUTF8(il2cpp_type_get_name(il2cpp_method_get_param(m, 0))) == paramType) return m;
                }
            }
            return IntPtr.Zero;
        }

        public static IntPtr Method(IntPtr klass, string name, int argc)
        {
            for (var k = klass; k != IntPtr.Zero; k = il2cpp_class_get_parent(k))
            {
                var m = il2cpp_class_get_method_from_name(k, name, argc);
                if (m != IntPtr.Zero) return m;
            }
            return IntPtr.Zero;
        }

        public static IntPtr Invoke(IntPtr m, IntPtr obj, params IntPtr[] refArgs)
        {
            if (m == IntPtr.Zero) return IntPtr.Zero;
            IntPtr exc = IntPtr.Zero;
            IntPtr* args = stackalloc IntPtr[Math.Max(1, refArgs.Length)];
            for (int i = 0; i < refArgs.Length; i++) args[i] = refArgs[i];
            var r = il2cpp_runtime_invoke(m, obj, args, ref exc);
            if (exc != IntPtr.Zero) throw new Exception("il2cpp 예외: " + Str(m));
            return r;
        }
        // 값 형식 인자(포인터로 전달)
        public static IntPtr InvokeRaw(IntPtr m, IntPtr obj, IntPtr valuePtr) => Invoke(m, obj, valuePtr);
        public static IntPtr InvokeRaw2(IntPtr m, IntPtr obj, IntPtr a, IntPtr b) => Invoke(m, obj, a, b);

        public static IntPtr Str(string s) => il2cpp_string_new(s);
        static string Str(IntPtr method) => Marshal.PtrToStringUTF8(il2cpp_method_get_name(method));
        public static string ReadStr(IntPtr s)
        {
            if (s == IntPtr.Zero) return "";
            int len = *(int*)((byte*)s + 16);
            return new string((char*)((byte*)s + 20), 0, len);
        }
        public static int ArrayLength(IntPtr a) => a == IntPtr.Zero ? 0 : (int)*(long*)((byte*)a + 24);
        public static IntPtr ArrayGet(IntPtr a, int i) => ((IntPtr*)((byte*)a + ArrayDataOffset))[i];

        public static void DumpClasses(string[] keys)
        {
            var sb = new StringBuilder();
            int found = 0;
            foreach (var img in _images)
            {
                var imgName = Marshal.PtrToStringUTF8(il2cpp_image_get_name(img));
                ulong cnt = (ulong)il2cpp_image_get_class_count(img);
                for (ulong i = 0; i < cnt; i++)
                {
                    var k = il2cpp_image_get_class(img, (UIntPtr)i);
                    var name = Marshal.PtrToStringUTF8(il2cpp_class_get_name(k)) ?? "";
                    bool hit = false; foreach (var key in keys) if (name.Contains(key)) { hit = true; break; }
                    if (!hit) continue;
                    found++;
                    var ns = Marshal.PtrToStringUTF8(il2cpp_class_get_namespace(k));
                    var parent = il2cpp_class_get_parent(k);
                    sb.AppendLine($"[{imgName}] {ns}.{name} : {(parent == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(il2cpp_class_get_name(parent)))}");
                    IntPtr it = IntPtr.Zero, f;
                    while ((f = il2cpp_class_get_fields(k, ref it)) != IntPtr.Zero)
                        sb.AppendLine($"    field {Marshal.PtrToStringUTF8(il2cpp_field_get_name(f))} : {Marshal.PtrToStringUTF8(il2cpp_type_get_name(il2cpp_field_get_type(f)))} @{il2cpp_field_get_offset(f)}");
                    it = IntPtr.Zero; IntPtr m;
                    while ((m = il2cpp_class_get_methods(k, ref it)) != IntPtr.Zero)
                        sb.AppendLine($"    method {Marshal.PtrToStringUTF8(il2cpp_method_get_name(m))}({il2cpp_method_get_param_count(m)})");
                }
            }
            var path = Path.Combine(Paths.BepInExRootPath, "class_dump.txt");
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            Plugin.L.LogInfo($"클래스 덤프 {found}개 -> {path}");
        }
    }
}
