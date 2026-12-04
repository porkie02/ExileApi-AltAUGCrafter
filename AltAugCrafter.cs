using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using ExileCore;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using ImGuiNET;

namespace AltAugCrafter
{
    public class AltAugCrafter : BaseSettingsPlugin<AltAugCrafterSettings>
    {
        private const string AltPath = "Metadata/Items/Currency/CurrencyRerollMagic";
        private const string AugPath = "Metadata/Items/Currency/CurrencyAddModToMagic";

        private enum State { Decide, WaitCursor, WaitResult }

        private class Rule
        {
            public Regex Pattern;
            public int? MinValue;
            public string Source;
        }

        private class ModInfo
        {
            public bool IsPrefix;
            public string RawName;
            public string Group;
            public List<int> Values;
            public bool Matches;
        }

        private class Evaluation
        {
            public ItemRarity Rarity;
            public List<ModInfo> Mods = new List<ModInfo>();
            public int PrefixCount => Mods.Count(m => m.IsPrefix);
            public int SuffixCount => Mods.Count(m => !m.IsPrefix);
            public bool PrefixHit => Mods.Any(m => m.IsPrefix && m.Matches);
            public bool SuffixHit => Mods.Any(m => !m.IsPrefix && m.Matches);
            public bool Done;
            public string Signature;
        }

        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private readonly Random _rng = new Random();

        private List<Rule> _prefixRules = new List<Rule>();
        private List<Rule> _suffixRules = new List<Rule>();

        private bool _running;
        private bool _hotkeyWasDown;
        private State _state;
        private long _nextActionAt;
        private long _stateStartedAt;
        private string _pendingSignature;
        private bool _pendingIsAug;
        private int _altsUsed;
        private int _augsUsed;
        private string _status = "Idle";
        private Evaluation _lastEval;

        public override bool Initialise()
        {
            Name = "AltAug Crafter";
            return true;
        }

        public override void Render()
        {
            HandleHotkey();

            if (_running)
            {
                try { Step(); }
                catch (Exception e) { Stop("Error: " + e.Message); }
            }
            else if (Settings.ShowOverlay)
            {
                // Keep the overlay live while idle so you can inspect mods / write rules.
                try
                {
                    _prefixRules = ParseRules(Settings.Prefixes.Value);
                    _suffixRules = ParseRules(Settings.Suffixes.Value);
                    var target = FindTarget();
                    _lastEval = target?.Item != null ? Evaluate(target.Item) : null;
                }
                catch { _lastEval = null; }
            }

            if (Settings.ShowOverlay) DrawOverlay();
            DrawWarningPopup();
        }

        // ---------------------------------------------------------------- control

        private void HandleHotkey()
        {
            bool down = (GetAsyncKeyState((int)Settings.StartStopKey.Value) & 0x8000) != 0;
            if (down && !_hotkeyWasDown)
            {
                if (_running) Stop("Stopped by user");
                else Start();
            }
            _hotkeyWasDown = down;
        }

        private void Start()
        {
            _prefixRules = ParseRules(Settings.Prefixes.Value);
            _suffixRules = ParseRules(Settings.Suffixes.Value);
            if (_prefixRules.Count == 0 && _suffixRules.Count == 0)
            {
                _status = "Add at least one prefix or suffix rule first";
                return;
            }

            if (HoverMode)
            {
                var p = CursorClientPos();
                var hovered = ItemAtPoint(p.x, p.y);
                if (hovered?.Item == null || hovered.Item.Path.StartsWith("Metadata/Items/Currency"))
                {
                    _status = "Hover the item you want to craft, then press the hotkey";
                    return;
                }
                _lockX = p.x;
                _lockY = p.y;
            }

            _altsUsed = 0;
            _augsUsed = 0;
            _warning = null;
            _popupOpen = false;
            _failStreak = 0;
            _augFailedSignature = null;
            _log.Clear();
            _state = State.Decide;
            _nextActionAt = 0;
            _running = true;
            _status = "Running";
            _missingSince = -1;
            try { EnsureCatalog(force: true); } catch { }
            LogMessage("AltAug Crafter started", 3);
        }

        private string _warning;

        private bool _popupOpen;

        /// <summary>Stop, make sure nothing is left on the cursor, and show a closable pop-up.</summary>
        private void Warn(string message)
        {
            if (CursorAction() != MouseActionType.Free)
            {
                mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, 0); // right-click drops currency use mode
                Thread.Sleep(20);
                mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, 0);
            }

            _warning = message;
            _popupOpen = true;
            Stop(message);
            AddLog("STOPPED: " + message);
            if (Settings.WarningSound)
                try { MessageBeep(0x30); } catch { } // MB_ICONEXCLAMATION
        }

        private void DrawWarningPopup()
        {
            if (!_popupOpen || _warning == null) return;

            var io = ImGui.GetIO();
            ImGui.SetNextWindowPos(new System.Numerics.Vector2(io.DisplaySize.X * 0.5f, io.DisplaySize.Y * 0.35f),
                ImGuiCond.Appearing, new System.Numerics.Vector2(0.5f, 0.5f));

            if (ImGui.Begin("AltAug Crafter - Stopped##warningPopup", ref _popupOpen,
                    ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse))
            {
                ImGui.SetWindowFontScale(1.5f);
                ImGui.TextColored(new System.Numerics.Vector4(1f, 0.3f, 0.3f, 1f), _warning);
                ImGui.SetWindowFontScale(1f);
                ImGui.Spacing();
                ImGui.Text($"Crafting stopped after {_altsUsed} alterations and {_augsUsed} augmentations.");
                ImGui.Text("Restock, then hover the item and press the hotkey to continue.");
                ImGui.Spacing();
                if (ImGui.Button("Close", new System.Numerics.Vector2(120, 0))) _popupOpen = false;
            }
            ImGui.End();
        }

        private void Stop(string reason)
        {
            _running = false;
            _status = $"{reason}  (alts: {_altsUsed}, augs: {_augsUsed})";
            LogMessage("AltAug Crafter: " + _status, 5);
        }

        // ---------------------------------------------------------------- main loop

        private void Step()
        {
            if (!GameController.Window.IsForeground()) { Stop("Game window lost focus"); return; }

            long now = _sw.ElapsedMilliseconds;
            if (now < _nextActionAt) return;

            var target = FindTarget();
            if (target?.Item == null)
            {
                // The stash/inventory slot is briefly rebuilt when the item changes - wait it out.
                if (_missingSince < 0) _missingSince = now;
                if (now - _missingSince < 2000) return;

                Stop(HoverMode
                    ? "Target item is no longer visible (stash/inventory closed or tab changed)"
                    : $"No item at inventory cell ({Settings.TargetX.Value}, {Settings.TargetY.Value}) - is the inventory open?");
                return;
            }

            _missingSince = -1;

            switch (_state)
            {
                case State.Decide:
                    Decide(target, now);
                    break;

                case State.WaitCursor:
                    if (CursorAction() == MouseActionType.UseItem)
                    {
                        Click(target, rightButton: false);
                        _state = State.WaitResult;
                        _stateStartedAt = now;
                        _nextActionAt = now + 30;
                    }
                    else if (now - _stateStartedAt > Settings.ResultTimeout.Value)
                    {
                        Recover(now, "could not pick up the " + (_pendingIsAug ? "augmentation" : "alteration") + " orb");
                    }
                    break;

                case State.WaitResult:
                    var sig = Evaluate(target.Item).Signature;
                    bool changed = sig != _pendingSignature;
                    bool timedOut = now - _stateStartedAt > Settings.ResultTimeout.Value;

                    if (changed || (timedOut && CursorAction() == MouseActionType.Free))
                    {
                        // Timed out but cursor is free = orb was used and rolled the identical mod.
                        if (_pendingIsAug) _augsUsed++; else _altsUsed++;
                        _failStreak = 0;
                        AddLog($"{(_pendingIsAug ? "AUG" : "ALT")} applied{(changed ? "" : " (same roll)")}");
                        _state = State.Decide;
                        _nextActionAt = now + Settings.ActionDelay.Value + _rng.Next(Settings.RandomDelay.Value + 1);
                    }
                    else if (timedOut)
                    {
                        Recover(now, (_pendingIsAug ? "augmentation" : "alteration") + " orb was not applied");
                    }
                    break;
            }
        }

        private void Decide(NormalInventoryItem target, long now)
        {
            var ev = Evaluate(target.Item);
            _lastEval = ev;

            if (ev.Rarity == ItemRarity.Normal) { Stop("Item is normal - use a transmutation orb first"); return; }
            if (ev.Rarity != ItemRarity.Magic) { Stop($"Item is {ev.Rarity}, not magic"); return; }
            if (ev.Done) { Stop("SUCCESS - target mods hit!"); return; }

            if (CursorAction() != MouseActionType.Free) { Stop("Cursor is busy (holding an item or orb)"); return; }

            bool useAug = ShouldAugment(ev) && ev.Signature != _augFailedSignature;
            NormalInventoryItem orb = null;

            if (useAug)
            {
                orb = FindCurrency(AugPath);
                if (orb == null) { Warn("OUT OF AUGMENTATION ORBS"); return; }
            }
            else
            {
                if (_altsUsed >= Settings.MaxAlts.Value) { Stop("Max alterations reached"); return; }
                orb = FindCurrency(AltPath);
                if (orb == null) { Warn("OUT OF ALTERATION ORBS"); return; }
            }

            _pendingSignature = ev.Signature;
            _pendingIsAug = useAug;
            AddLog($"P:{ev.PrefixCount}{(ev.PrefixHit ? "(hit)" : "")} S:{ev.SuffixCount}{(ev.SuffixHit ? "(hit)" : "")} -> {(useAug ? "AUG" : "ALT")}");

            Click(orb, rightButton: true);
            _state = State.WaitCursor;
            _stateStartedAt = now;
            _nextActionAt = now + 30;
        }

        private long _missingSince = -1;
        private int _failStreak;
        private string _augFailedSignature;
        private readonly List<string> _log = new List<string>();

        private void AddLog(string line)
        {
            _log.Add($"{DateTime.Now:HH:mm:ss} {line}");
            if (_log.Count > 10) _log.RemoveAt(0);
        }

        /// <summary>
        /// An orb didn't go through. Drop whatever is held, remember that augmenting failed
        /// on this exact item state (so we alt instead), and try again - up to 3 times in a row.
        /// </summary>
        private void Recover(long now, string what)
        {
            AddLog("FAILED: " + what);
            if (CursorAction() != MouseActionType.Free)
            {
                mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, 0); // right-click cancels currency use mode
                Thread.Sleep(20);
                mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, 0);
            }

            if (_pendingIsAug) _augFailedSignature = _pendingSignature;

            if (++_failStreak >= 3)
            {
                Stop("Stopped: " + what + " 3 times in a row");
                return;
            }

            _state = State.Decide;
            _nextActionAt = now + 300;
        }

        /// <summary>
        /// Augment only when the item has a single affix and filling the open slot can
        /// complete the goal.
        /// </summary>
        private bool ShouldAugment(Evaluation ev)
        {
            if (!Settings.UseAugs) return false;
            if (ev.Mods.Count == 0) return true;
            if (ev.Mods.Count != 1) return false;

            var existing = ev.Mods[0];
            bool openSideHasRules = existing.IsPrefix ? _suffixRules.Count > 0 : _prefixRules.Count > 0;
            if (!openSideHasRules) return false;

            if (!Settings.RequireBoth) return true; // any single hit finishes, open side might be it

            // Both mode: the existing affix must already satisfy its own side.
            var ownRules = existing.IsPrefix ? _prefixRules : _suffixRules;
            return ownRules.Count == 0 || existing.Matches;
        }

        // ---------------------------------------------------------------- item reading

        private Evaluation Evaluate(Entity item)
        {
            var ev = new Evaluation();
            var mods = item.GetComponent<Mods>();
            if (mods == null) { ev.Signature = "none"; return ev; }

            ev.Rarity = mods.ItemRarity;

            foreach (var m in mods.ItemMods)
            {
                var affix = m.ModRecord?.AffixType;
                if (affix != ModType.Prefix && affix != ModType.Suffix) continue;

                var info = new ModInfo
                {
                    IsPrefix = affix == ModType.Prefix,
                    RawName = m.RawName ?? "",
                    Group = m.Group ?? "",
                    Values = m.Values?.ToList() ?? new List<int>()
                };
                info.Matches = (info.IsPrefix ? _prefixRules : _suffixRules).Any(r => RuleMatches(r, info));
                ev.Mods.Add(info);
            }

            bool pOk = _prefixRules.Count == 0 || ev.PrefixHit;
            bool sOk = _suffixRules.Count == 0 || ev.SuffixHit;
            bool anyRules = _prefixRules.Count + _suffixRules.Count > 0;

            ev.Done = anyRules && (Settings.RequireBoth
                ? pOk && sOk
                : (_prefixRules.Count > 0 && ev.PrefixHit) || (_suffixRules.Count > 0 && ev.SuffixHit));

            ev.Signature = ev.Rarity + "|" + string.Join("|",
                ev.Mods.Select(x => x.RawName + ":" + string.Join(",", x.Values)));
            return ev;
        }

        private static bool RuleMatches(Rule rule, ModInfo mod)
        {
            if (!rule.Pattern.IsMatch(mod.RawName) && !rule.Pattern.IsMatch(mod.Group)) return false;
            if (rule.MinValue == null) return true;
            return mod.Values.Count > 0 && mod.Values[0] >= rule.MinValue.Value;
        }

        private static readonly Regex RuleSyntax = new Regex(@"^(.+?)(?::(\d+))?$", RegexOptions.Compiled);

        private List<Rule> ParseRules(string text)
        {
            var rules = new List<Rule>();
            if (string.IsNullOrWhiteSpace(text)) return rules;

            foreach (var part in text.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0))
            {
                var m = RuleSyntax.Match(part);
                if (!m.Success) continue;
                try
                {
                    rules.Add(new Rule
                    {
                        Pattern = new Regex(m.Groups[1].Value.Trim(), RegexOptions.IgnoreCase),
                        MinValue = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : (int?)null,
                        Source = part
                    });
                }
                catch (ArgumentException)
                {
                    LogError($"AltAug Crafter: invalid regex in rule '{part}'", 5);
                }
            }
            return rules;
        }

        // ---------------------------------------------------------------- inventory

        private bool HoverMode => Settings.TargetMode.Value != AltAugCrafterSettings.ModeInventoryCell;

        private float _lockX = -1, _lockY = -1;   // client coords of the locked target (hover mode)
        private float _previewX = -1, _previewY = -1;

        private NormalInventoryItem FindTarget()
        {
            if (!HoverMode)
            {
                var ui = GameController.IngameState.IngameUi;
                if (!ui.InventoryPanel.IsVisible) return null;
                return ui.InventoryPanel[InventoryIndex.PlayerInventory]?.VisibleInventoryItems?.FirstOrDefault(i =>
                    i.InventPosX == Settings.TargetX.Value && i.InventPosY == Settings.TargetY.Value);
            }

            if (_running) return ItemAtPoint(_lockX, _lockY);

            // Idle preview: follow the mouse, but remember the last non-currency item hovered
            // so the overlay / mod picker keep showing it when you move to the settings window.
            var p = CursorClientPos();
            var hovered = ItemAtPoint(p.x, p.y);
            if (hovered?.Item != null && !hovered.Item.Path.StartsWith("Metadata/Items/Currency"))
            {
                _previewX = p.x;
                _previewY = p.y;
                return hovered;
            }
            return ItemAtPoint(_previewX, _previewY);
        }

        /// <summary>All item elements currently visible in the player inventory and the open stash tab.</summary>
        private IEnumerable<NormalInventoryItem> VisibleItems()
        {
            var ui = GameController.IngameState.IngameUi;

            if (ui.InventoryPanel.IsVisible)
            {
                var inv = ui.InventoryPanel[InventoryIndex.PlayerInventory]?.VisibleInventoryItems;
                if (inv != null) foreach (var i in inv) if (i?.Item != null) yield return i;
            }

            if (ui.StashElement.IsVisible)
            {
                var stash = ui.StashElement.VisibleStash?.VisibleInventoryItems;
                if (stash != null) foreach (var i in stash) if (i?.Item != null) yield return i;
            }
        }

        private NormalInventoryItem ItemAtPoint(float x, float y)
        {
            if (x < 0 || y < 0) return null;
            foreach (var i in VisibleItems())
            {
                var r = i.GetClientRect();
                if (x >= r.X && x <= r.X + r.Width && y >= r.Y && y <= r.Y + r.Height)
                    return i;
            }
            return null;
        }

        private (float x, float y) CursorClientPos()
        {
            GetCursorPos(out var pt);
            var win = GameController.Window.GetWindowRectangle();
            return (pt.X - win.X, pt.Y - win.Y);
        }

        private NormalInventoryItem FindCurrency(string path)
        {
            var ui = GameController.IngameState.IngameUi;
            var target = FindTarget();
            var targetRect = target?.GetClientRect();

            bool IsTarget(NormalInventoryItem i)
            {
                if (target == null) return false;
                var r = i.GetClientRect();
                return Math.Abs(r.X - targetRect.Value.X) < 1 && Math.Abs(r.Y - targetRect.Value.Y) < 1;
            }

            if (ui.InventoryPanel.IsVisible)
            {
                var found = ui.InventoryPanel[InventoryIndex.PlayerInventory]?.VisibleInventoryItems?
                    .FirstOrDefault(i => i.Item?.Path == path && !IsTarget(i));
                if (found != null) return found;
            }

            if (Settings.UseStashCurrency && ui.StashElement.IsVisible)
                return ui.StashElement.VisibleStash?.VisibleInventoryItems?
                    .FirstOrDefault(i => i.Item?.Path == path && !IsTarget(i));

            return null;
        }

        private MouseActionType CursorAction()
        {
            return GameController.IngameState.IngameUi.Cursor.Action;
        }

        // ---------------------------------------------------------------- input

        private void Click(NormalInventoryItem element, bool rightButton)
        {
            var rect = element.GetClientRect();
            var win = GameController.Window.GetWindowRectangle();

            int x = (int)(win.X + rect.X + rect.Width * (0.3 + _rng.NextDouble() * 0.4));
            int y = (int)(win.Y + rect.Y + rect.Height * (0.3 + _rng.NextDouble() * 0.4));

            SetCursorPos(x, y);
            Thread.Sleep(15 + _rng.Next(15));
            mouse_event(rightButton ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
            Thread.Sleep(10 + _rng.Next(20));
            mouse_event(rightButton ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
        }

        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;

        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] private static extern bool MessageBeep(uint type);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        private static void mouse_event(uint flags, int dx, int dy, int data, int extra) =>
            mouse_event(flags, (uint)dx, (uint)dy, (uint)data, UIntPtr.Zero);

        // ---------------------------------------------------------------- mod picker (settings)

        private List<ModGroupEntry> _catalog = new List<ModGroupEntry>();
        private Dictionary<string, (ModGroupEntry Group, ModTier Tier)> _keyLookup =
            new Dictionary<string, (ModGroupEntry, ModTier)>();
        private string _catalogKey;
        private string _catalogError;
        private string _pickerSearch = "";
        private int _pickerSide; // 0 = prefix, 1 = suffix
        private ModGroupEntry _pickerGroup;
        private int _pickerTier; // 0 = any tier, n = "Tn or better"
        private int _pickerMinValue;

        private void EnsureCatalog(bool force = false)
        {
            Entity item = null;
            try { item = FindTarget()?.Item; } catch { }

            var key = (Settings.OnlyRollable ? item?.Path ?? "<none>" : "<all>");
            if (!force && key == _catalogKey) return;
            _catalogKey = key;

            bool filter = Settings.OnlyRollable && item != null;
            _catalog = ModCatalog.Build(GameController, item, filter, out _catalogError);
            _keyLookup = new Dictionary<string, (ModGroupEntry, ModTier)>();
            foreach (var g in _catalog)
                foreach (var t in g.Tiers)
                    _keyLookup[t.Key] = (g, t);

            if (Settings.OnlyRollable && item == null)
                _catalogError = "Open your inventory with the item in the target cell to filter by base type. Showing all mods.";

            if (_pickerGroup != null && !_catalog.Contains(_pickerGroup)) _pickerGroup = null;
        }

        public override void DrawSettings()
        {
            base.DrawSettings();

            ImGui.Separator();
            ImGui.Text("Mod picker - choose the prefixes / suffixes you need");

            try { EnsureCatalog(); }
            catch (Exception e) { _catalogError = "Failed to read mods: " + e.Message; }

            if (ImGui.Button("Refresh mod list")) EnsureCatalog(force: true);
            ImGui.SameLine();
            ImGui.Text($"{_catalog.Count(g => g.IsPrefix)} prefix / {_catalog.Count(g => !g.IsPrefix)} suffix groups");
            if (!string.IsNullOrEmpty(ModCatalog.LastItemTags))
                ImGui.TextDisabled("Item tags: " + ModCatalog.LastItemTags);
            if (_catalogError != null)
                ImGui.TextColored(new System.Numerics.Vector4(1f, 0.7f, 0.3f, 1f), _catalogError);

            int side = _pickerSide;
            ImGui.RadioButton("Prefix", ref side, 0);
            ImGui.SameLine();
            ImGui.RadioButton("Suffix", ref side, 1);
            if (side != _pickerSide) { _pickerSide = side; _pickerGroup = null; _pickerTier = 0; }

            ImGui.InputText("Search", ref _pickerSearch, 128);

            bool wantPrefix = _pickerSide == 0;
            var options = _catalog
                .Where(g => g.IsPrefix == wantPrefix)
                .Where(g => _pickerSearch.Length == 0 ||
                            g.Label.IndexOf(_pickerSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            g.Tiers.Any(t => t.Name.IndexOf(_pickerSearch, StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList();

            if (ImGui.BeginCombo("Mod", _pickerGroup?.Label ?? $"Select a {(wantPrefix ? "prefix" : "suffix")}... ({options.Count})"))
            {
                for (int i = 0; i < options.Count; i++)
                {
                    var g = options[i];
                    if (ImGui.Selectable($"{g.Label}##g{i}", g == _pickerGroup))
                    {
                        _pickerGroup = g;
                        _pickerTier = 0;
                    }
                }
                ImGui.EndCombo();
            }

            if (_pickerGroup != null)
            {
                string TierLabel(ModTier t) =>
                    $"T{t.TierNumber}{(t.TierNumber > 1 ? " or better" : "")}  {t.Name}  (ilvl {t.MinLevel})  [{t.Ranges}]";

                var current = _pickerTier == 0 ? "Any tier" : TierLabel(_pickerGroup.Tiers[_pickerTier - 1]);
                if (ImGui.BeginCombo("Tier", current))
                {
                    if (ImGui.Selectable("Any tier##t0", _pickerTier == 0)) _pickerTier = 0;
                    for (int i = 0; i < _pickerGroup.Tiers.Count; i++)
                        if (ImGui.Selectable($"{TierLabel(_pickerGroup.Tiers[i])}##t{i + 1}", _pickerTier == i + 1))
                            _pickerTier = i + 1;
                    ImGui.EndCombo();
                }

                ImGui.InputInt("Min first value (0 = off)", ref _pickerMinValue);
                if (_pickerMinValue < 0) _pickerMinValue = 0;

                if (ImGui.Button("Add requirement"))
                {
                    var keys = (_pickerTier == 0 ? _pickerGroup.Tiers : _pickerGroup.Tiers.Take(_pickerTier))
                        .Select(t => Regex.Escape(t.Key));
                    var rule = "^(?:" + string.Join("|", keys) + ")$" + (_pickerMinValue > 0 ? ":" + _pickerMinValue : "");
                    var node = _pickerGroup.IsPrefix ? Settings.Prefixes : Settings.Suffixes;
                    node.Value = string.IsNullOrWhiteSpace(node.Value) ? rule : node.Value + ", " + rule;
                }
            }

            ImGui.Separator();
            DrawRuleList("Required prefixes", Settings.Prefixes);
            DrawRuleList("Required suffixes", Settings.Suffixes);
        }

        private void DrawRuleList(string title, ExileCore.Shared.Nodes.TextNode node)
        {
            ImGui.Text(title + ":");
            var parts = (node.Value ?? "").Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count == 0) { ImGui.TextDisabled("  (none)"); return; }

            for (int i = 0; i < parts.Count; i++)
            {
                if (ImGui.SmallButton($"X##{title}{i}"))
                {
                    parts.RemoveAt(i);
                    node.Value = string.Join(", ", parts);
                    return;
                }
                ImGui.SameLine();
                ImGui.Text(DescribeRule(parts[i]));
            }
        }

        private static readonly Regex PickerRule = new Regex(@"^\^\(\?:(.+)\)\$(?::(\d+))?$");

        private string DescribeRule(string rule)
        {
            var m = PickerRule.Match(rule);
            if (!m.Success) return rule; // hand-written regex

            var keys = m.Groups[1].Value.Split('|').Select(Regex.Unescape).ToList();
            var known = keys.Where(k => _keyLookup.ContainsKey(k)).Select(k => _keyLookup[k]).ToList();
            if (known.Count == 0) return rule;

            var group = known[0].Group;
            int worst = known.Max(k => k.Tier.TierNumber);
            string tiers = worst >= group.Tiers.Count ? "any tier" : (worst == 1 ? "T1 only" : $"T{worst} or better");
            string min = m.Groups[2].Success ? $", min {m.Groups[2].Value}" : "";
            return $"{group.Group} ({tiers}{min})";
        }

        // ---------------------------------------------------------------- overlay

        private void DrawOverlay()
        {
            ImGui.SetNextWindowSize(new System.Numerics.Vector2(420, 0), ImGuiCond.FirstUseEver);
            if (!ImGui.Begin("AltAug Crafter", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.End();
                return;
            }

            ImGui.Text($"Status: {(_running ? "RUNNING" : _status)}");
            ImGui.Text($"Alts used: {_altsUsed} / {Settings.MaxAlts.Value}    Augs used: {_augsUsed}");
            ImGui.Text(HoverMode
                ? $"Hotkey: {Settings.StartStopKey.Value}    Target: hovered item"
                : $"Hotkey: {Settings.StartStopKey.Value}    Target cell: ({Settings.TargetX.Value}, {Settings.TargetY.Value})");
            ImGui.Separator();

            var ev = _lastEval;
            if (ev == null)
            {
                ImGui.Text(HoverMode
                    ? "Hover the item to craft (stash or inventory)."
                    : "No item at target cell (open inventory).");
            }
            else
            {
                ImGui.Text($"Rarity: {ev.Rarity}   Prefixes: {ev.PrefixCount}/1   Suffixes: {ev.SuffixCount}/1");
                foreach (var m in ev.Mods)
                {
                    var color = m.Matches
                        ? new System.Numerics.Vector4(0.3f, 1f, 0.3f, 1f)
                        : new System.Numerics.Vector4(0.8f, 0.8f, 0.8f, 1f);
                    var tier = _keyLookup.TryGetValue(m.RawName, out var info) ? $"T{info.Tier.TierNumber} " : "";
                    ImGui.TextColored(color,
                        $"{(m.IsPrefix ? "[P]" : "[S]")} {tier}{m.RawName}  ({m.Group})  [{string.Join(", ", m.Values)}]");
                }
                if (ev.Done) ImGui.TextColored(new System.Numerics.Vector4(0.3f, 1f, 0.3f, 1f), "Target reached!");
            }

            if (_log.Count > 0)
            {
                ImGui.Separator();
                foreach (var line in _log) ImGui.TextDisabled(line);
            }

            ImGui.End();
        }
    }
}
