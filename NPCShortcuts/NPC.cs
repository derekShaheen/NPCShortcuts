using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NPCShortcuts
{
    public class NPC
    {
        public required string Name { get; set; }
        public string Ctrl { get; set; }
        public string Alt { get; set; }
        public string CtrlAlt { get; set; }

        public override string ToString()
        {
            return $"{Name} (Ctrl: {Ctrl}, Alt: {Alt}, Ctrl+Alt: {CtrlAlt})";
        }
    }
}
