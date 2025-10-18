using GameHelper.Plugin;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace NPCShortcuts
{
    public sealed class NPCShortcutsSettings : IPSettings
    {
        public bool Enable = true;

        public int MaxDistanceWorld = 600;     // world units from player to NPC
        public int YOffsetPx = 24;             // screen-space offset above head
        public bool DrawShadow = true;

        public bool ShowName = true;
        public bool ShowCtrl = true;
        public bool ShowAlt = true;
        public bool ShowCtrlAlt = true;

        public bool DebugOverlay = false;     // shows counts and first few matches
    }
}
