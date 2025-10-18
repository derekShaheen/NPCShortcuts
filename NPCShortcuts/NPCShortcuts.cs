// NPCShortcutsPlugin.cs
using Coroutine;
using GameHelper;
using GameHelper.CoroutineEvents;
using GameHelper.Plugin;
using GameHelper.RemoteEnums;
using GameHelper.RemoteObjects.Components;
using GameHelper.RemoteObjects.States;
using GameHelper.RemoteObjects.States.InGameStateObjects;
using GameHelper.Utils;
using GameOffsets.Natives;
using ImGuiNET;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Numerics;
using System.Xml.Linq;

namespace NPCShortcuts
{
    public sealed class NPCShortcutsPlugin : PCore<NPCShortcutsSettings>
    {
        private ActiveCoroutine _onAreaChange;
        private Vector2? defaultLargeMapCenter;
        private bool isMenuOpen;

        public Vector4 TextColor = new(1f, 1f, 1f, 1f);
        public Vector4 ShadowColor = new(0f, 0f, 0f, 1f);

        private readonly Dictionary<string, NPC> _byName = new();
        private readonly Dictionary<string, string> _pathToName = new();

        private string SettingsPath =>
            Path.Join(this.DllDirectory, "config", "NPCShortcuts.settings.json");

        private string DbPath =>
            Path.Join(this.DllDirectory, "config", "NPCShortcuts.npcs.json");

        public override void OnEnable(bool isGameOpened)
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    var loaded = JsonConvert.DeserializeObject<NPCShortcutsSettings>(json);
                    if (loaded != null) this.Settings = loaded;
                }
            }
            catch { }

            LoadNpcDb();

            _onAreaChange = CoroutineHandler.Start(OnAreaChange(), "", 0);
        }

        public override void OnDisable()
        {
            _onAreaChange?.Cancel();
            _onAreaChange = null;
        }

        public override void SaveSettings()
        {
            try
            {
                var dir = Path.GetDirectoryName(SettingsPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(this.Settings, Formatting.Indented));
            }
            catch { }
        }

        public override void DrawSettings()
        {
            ImGui.Checkbox("Enable##NPCS", ref Settings.Enable);
            ImGui.SameLine();
            if (ImGui.Button("Reload NPC DB##NPCS"))
            {
                LoadNpcDb();
            }

            ImGui.Separator();

            if (ImGui.CollapsingHeader("Common Settings##NPCS_Common"))
            {
                ImGui.DragInt("Max distance (world units)##NPCS", ref Settings.MaxDistanceWorld, 1, 0, 5000);
                ImGui.DragInt("Text Y offset (px)##NPCS", ref Settings.YOffsetPx, 1, -200, 400);
                ImGui.Checkbox("Shadow##NPCS", ref Settings.DrawShadow);

                ImGui.Separator();
                ImGui.TextUnformatted("Fields");
                ImGui.Checkbox("Ctrl##NPCS", ref Settings.ShowCtrl);
                ImGui.SameLine();
                ImGui.Checkbox("Alt##NPCS", ref Settings.ShowAlt);
                ImGui.SameLine();
                ImGui.Checkbox("Ctrl+Alt##NPCS", ref Settings.ShowCtrlAlt);
            }

            if (ImGui.CollapsingHeader("Debug##NPCS_Debug"))
            {
                ImGui.Checkbox("Enable Debug Overlay##NPCS", ref Settings.DebugOverlay);
                if (ImGui.Button("Reset Defaults##NPCS"))
                {
                    this.Settings = new NPCShortcutsSettings();
                }

                if (_byName.Count > 0)
                {
                    ImGui.TextUnformatted($"DB Names: {_byName.Count}");
                    ImGui.TextUnformatted($"DB Paths: {_pathToName.Count}");
                }
                else
                {
                    ImGui.TextColored(new Vector4(1, 0.6f, 0, 1), "NPC DB not loaded or empty.");
                }
            }
        }

        public override void DrawUI()
        {
            if (!Settings.Enable) return;

            if (Core.States.GameCurrentState != GameStateTypes.InGameState
                && Core.States.GameCurrentState != GameStateTypes.EscapeState)
                return;

            var ig = Core.States.InGameStateObject;
            var world = ig.CurrentWorldInstance;
            var area = ig.CurrentAreaInstance;

            if (!Core.Process.Foreground) return;

            if (ig.GameUi.SkillTreeNodesUiElements.Count > 0) return;
            if (this.IsMenuOpen(ig)) return;

            if (!TryGetWorldPosition(area.Player, out var playerWorld)) return;

            var draw = ImGui.GetBackgroundDrawList();

            int totalAwake = 0;
            int totalNpcPathMatches = 0;
            var firstMatches = new List<string>();

            foreach (var kv in area.AwakeEntities)
            {
                totalAwake++;
                var e = kv.Value;
                if (e == null || !e.IsValid) continue;
                if (string.IsNullOrEmpty(e.Path)) continue;

                if (!_pathToName.TryGetValue(e.Path, out var name)) continue;
                if (!_byName.TryGetValue(name, out var info)) continue;

                if (!PassTargetableGate(e)) continue;

                totalNpcPathMatches++;
                firstMatches.Add(e.Path);

                if (!TryGetWorldPosition(e, out var pos)) continue;

                var dx = pos.X - playerWorld.X;
                var dy = pos.Y - playerWorld.Y;
                var dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist > Settings.MaxDistanceWorld) continue;

                var screen = world.WorldToScreen(pos, pos.Z);
                if (screen == Vector2.Zero) continue;

                var lines = BuildLinesColored(info, Settings);
                if (lines.Count == 0) continue;

                var anchor = new Vector2(screen.X, screen.Y - Settings.YOffsetPx);

                if (Settings.DrawShadow)
                {
                    var shadowCol = ImGuiHelper.Color(ShadowColor);
                    var offset = new Vector2(1, 1);
                    float y = 0f;
                    foreach (var segs in lines)
                    {
                        float lineWidth = MeasureLineWidth(segs);
                        float x = anchor.X - (lineWidth * 0.5f);
                        foreach (var (txt, _) in segs)
                        {
                            var sz = ImGui.CalcTextSize(txt);
                            var lp = new Vector2(x, anchor.Y + y);
                            draw.AddText(lp + offset, shadowCol, txt);
                            x += sz.X;
                        }
                        y += ImGui.GetFontSize();
                    }
                }

                {
                    float y = 0f;
                    foreach (var segs in lines)
                    {
                        float lineWidth = MeasureLineWidth(segs);
                        float x = anchor.X - (lineWidth * 0.5f);
                        foreach (var (txt, col) in segs)
                        {
                            var sz = ImGui.CalcTextSize(txt);
                            var lp = new Vector2(x, anchor.Y + y);
                            draw.AddText(lp, ImGuiHelper.Color(col), txt);
                            x += sz.X;
                        }
                        y += ImGui.GetFontSize();
                    }
                }

                if (Settings.DebugOverlay)
                {
                    var col = ImGuiHelper.Color(new Vector4(0f, 1f, 0f, 0.9f));
                    draw.AddCircleFilled(screen, 3f, col);
                }
            }

            if (Settings.DebugOverlay)
            {
                ImGui.SetNextWindowBgAlpha(0.15f);
                ImGui.Begin("NPCShortcuts Debug##NPCS", ImGuiWindowFlags.AlwaysAutoResize);
                ImGui.TextUnformatted("NPCShortcuts Debug");
                ImGui.Text($"Awake: {totalAwake}");
                ImGui.Text($"Path Matches (after targetable gate): {totalNpcPathMatches}");
                if (firstMatches.Count > 0)
                {
                    ImGui.Separator();
                    foreach (var p in firstMatches)
                    {
                        ImGui.TextColored(new Vector4(0f, 1f, 0f, 0.9f), $"- {p}");
                    }
                }
                ImGui.End();
            }
        }

        private void LoadNpcDb()
        {
            _byName.Clear();
            _pathToName.Clear();

            try
            {
                if (!File.Exists(DbPath))
                    return;

                var json = File.ReadAllText(DbPath);
                var root = JsonConvert.DeserializeObject<NpcDbRoot>(json);
                if (root?.NPCs == null) return;

                foreach (var rec in root.NPCs)
                {
                    if (string.IsNullOrWhiteSpace(rec.Name)) continue;

                    var npc = new NPC
                    {
                        Name = rec.Name,
                        Ctrl = rec.Ctrl,
                        Alt = rec.Alt,
                        CtrlAlt = rec.CtrlAlt
                    };

                    _byName[rec.Name] = npc;

                    if (rec.Paths != null)
                    {
                        foreach (var p in rec.Paths)
                        {
                            if (!string.IsNullOrWhiteSpace(p))
                                _pathToName[p] = rec.Name;
                        }
                    }
                }
            }
            catch
            {
                _byName.Clear();
                _pathToName.Clear();
            }
        }

        private bool IsMenuOpen(InGameState inGame)
        {
            var largeMap = inGame.GameUi.LargeMap;
            var currentCenter = largeMap.Center;

            if (!this.defaultLargeMapCenter.HasValue)
            {
                this.defaultLargeMapCenter = currentCenter;
                this.isMenuOpen = false;
                return false;
            }

            const float menuThreshold = 0.00005f;
            var delta = Math.Abs(currentCenter.X - this.defaultLargeMapCenter.Value.X);

            if (delta >= menuThreshold)
            {
                this.isMenuOpen = true;
                return true;
            }

            this.isMenuOpen = false;
            this.defaultLargeMapCenter = currentCenter;
            return false;
        }

        private static bool PassTargetableGate(dynamic e)
        {
            if (e.TryGetComponent<Targetable>(out Targetable t, true))
            {
                return t.IsTargetable;
            }
            return false;
        }

        private static List<List<(string Text, Vector4 Color)>> BuildLinesColored(NPC info, NPCShortcutsSettings s)
        {
            var lines = new List<List<(string, Vector4)>>();

            var blue = new Vector4(0.6f, 0.8f, 1f, 1f);   // light blue
            var yellow = new Vector4(1f, 1f, 0.2f, 1f);   // yellow
            var white = new Vector4(1f, 1f, 1f, 1f);   // white
            var green = new Vector4(0f, 0.8f, 0f, 1f);   // green

            if (s.ShowCtrl && !string.IsNullOrWhiteSpace(info.Ctrl))
            {
                lines.Add(new List<(string, Vector4)>
                {
                    ($"Ctrl: {info.Ctrl}", blue)
                });
            }

            if (s.ShowAlt && !string.IsNullOrWhiteSpace(info.Alt))
            {
                lines.Add(new List<(string, Vector4)>
                {
                    ($"Alt: {info.Alt}", yellow)
                });
            }

            if (s.ShowCtrlAlt && !string.IsNullOrWhiteSpace(info.CtrlAlt))
            {
                lines.Add(new List<(string, Vector4)>
                {
                    ("Ctrl", green),
                    ("Alt", green),
                    (": ", green),
                    (info.CtrlAlt, green)
                });
            }

            return lines;
        }

        private static float MeasureLineWidth(List<(string Text, Vector4 Color)> segs)
        {
            float w = 0f;
            foreach (var (txt, _) in segs)
                w += ImGui.CalcTextSize(txt).X;
            return w;
        }

        private static bool TryGetWorldPosition(dynamic e, out StdTuple3D<float> pos)
        {
            pos = default;
            try
            {
                if (e.TryGetComponent<Render>(out Render r, true))
                {
                    pos = r.WorldPosition;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private IEnumerator<Wait> OnAreaChange()
        {
            for (; ; )
            {
                yield return new Wait(RemoteEvents.AreaChanged);
            }
        }

        private sealed class NpcDbRoot
        {
            public List<NpcRecord> NPCs { get; set; }
        }

        private sealed class NpcRecord
        {
            public string Name { get; set; }
            public string Ctrl { get; set; }
            public string Alt { get; set; }
            public string CtrlAlt { get; set; }
            public List<string> Paths { get; set; }
        }
    }
}
