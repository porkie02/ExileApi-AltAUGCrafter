using System.Collections.Generic;
using System.Windows.Forms;
using ExileCore.Shared.Attributes;
using ExileCore.Shared.Interfaces;
using ExileCore.Shared.Nodes;

namespace AltAugCrafter
{
    public class AltAugCrafterSettings : ISettings
    {
        public ToggleNode Enable { get; set; } = new ToggleNode(false);

        [Menu("Start / Stop hotkey")]
        public HotkeyNode StartStopKey { get; set; } = new HotkeyNode(Keys.F6);

        [Menu("Target mode",
            "Hovered item: hover the item (stash or inventory, e.g. the currency tab crafting slot) and press the hotkey. " +
            "Inventory cell: always craft the item at the column/row below.")]
        public ListNode TargetMode { get; set; } = new ListNode
        {
            Values = new List<string> { ModeHovered, ModeInventoryCell },
            Value = ModeHovered
        };

        public const string ModeHovered = "Hovered item (when hotkey pressed)";
        public const string ModeInventoryCell = "Inventory cell";

        [Menu("Target item column","Inventory column (0 = leftmost, 11 = rightmost) of the item to craft")]
        public RangeNode<int> TargetX { get; set; } = new RangeNode<int>(0, 0, 11);

        [Menu("Target item row", "Inventory row (0 = top, 4 = bottom) of the item to craft")]
        public RangeNode<int> TargetY { get; set; } = new RangeNode<int>(0, 0, 4);

        [Menu("Only mods that can roll on the target item", "Filters the mod picker by the target item's base type")]
        public ToggleNode OnlyRollable { get; set; } = new ToggleNode(true);

        [Menu("Required prefixes (raw)",
            "Comma-separated rules. Each rule = regex matched against the mod's RawName or Group, " +
            "optionally followed by :minValue. Example: LocalIncreasedPhysicalDamagePercent:150, IncreasedLife:80")]
        public TextNode Prefixes { get; set; } = new TextNode("");

        [Menu("Required suffixes (raw)", "Same format as prefixes. Example: IncreasedAttackSpeed:20, CriticalStrikeChance")]
        public TextNode Suffixes { get; set; } = new TextNode("");

        [Menu("Need BOTH a prefix AND a suffix",
            "On: stop only when every non-empty list is matched. Off: stop as soon as any listed mod is hit.")]
        public ToggleNode RequireBoth { get; set; } = new ToggleNode(true);

        [Menu("Use augmentation orbs", "Augment when the item has 1 useful affix and an open slot on the other side")]
        public ToggleNode UseAugs { get; set; } = new ToggleNode(true);

        [Menu("Max alterations per run")]
        public RangeNode<int> MaxAlts { get; set; } = new RangeNode<int>(500, 1, 10000);

        [Menu("Delay between orbs (ms)")]
        public RangeNode<int> ActionDelay { get; set; } = new RangeNode<int>(120, 30, 2000);

        [Menu("Random extra delay (ms)")]
        public RangeNode<int> RandomDelay { get; set; } = new RangeNode<int>(60, 0, 1000);

        [Menu("Server response timeout (ms)", "How long to wait for the item's mods to update after using an orb")]
        public RangeNode<int> ResultTimeout { get; set; } = new RangeNode<int>(1500, 300, 5000);

        [Menu("Also take currency from open stash tab")]
        public ToggleNode UseStashCurrency { get; set; } = new ToggleNode(true);

        [Menu("Play sound when stopping with a warning")]
        public ToggleNode WarningSound { get; set; } = new ToggleNode(true);

        [Menu("Show overlay", "Shows the target item's mods (with RawNames) so you can write rules")]
        public ToggleNode ShowOverlay { get; set; } = new ToggleNode(true);
    }
}
