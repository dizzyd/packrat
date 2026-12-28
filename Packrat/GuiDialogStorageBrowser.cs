using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Packrat;

/// <summary>
/// A unified browser dialog for viewing and searching multiple container inventories at once.
/// </summary>
public class GuiDialogStorageBrowser : GuiDialog
{
    public override string ToggleKeyCombinationCode => null;
    public override double DrawOrder => 0.2;
    public override bool PrefersUngrabbedMouse => false;

    // Every open builds a new browser, so let the GUI manager drop each one on close
    // rather than keep every browser of the session loaded until the world ends
    public override bool UnregisterOnClose => true;

    private readonly SortedInventoryView _sortedInventory;
    private readonly List<BlockEntityContainer> _containers;
    private readonly ICoreClientAPI _capi;
    private readonly Action<SortMode> _onSortModeChanged;
    private readonly Action<IEnumerable<BlockEntityContainer>> _onQuickStack;
    private bool _disposed;

    private const int Cols = 10;
    private const int MaxVisibleRows = 8;
    private const string DialogName = "packrat-storage-browser";

    // Store inset bounds for scissor clipping in OnRenderGUI
    private ElementBounds _insetBounds;

    // Search filter
    private string _searchFilter = "";
    private List<EnumBlockMaterial> _matchedMaterials = new();
    private List<EnumFoodCategory> _matchedFoodCategories = new();

    // Flag to suppress key press after focusing search
    private bool _suppressNextKeyPress;

    // The slots the grid was composed with. The grid holds on to these objects, so it has to
    // be recomposed whenever the view would hand out different ones: the count changed, a
    // sorted view reordered itself, or a container replaced its slots on a server update.
    private readonly List<ItemSlot> _composedSlots = new();

    // Saved scroll position for preserving across recomposes
    private float _savedScrollPosition;

    // Track if search box had focus before recompose
    private bool _searchHadFocus;

    // Colors for container outlines (cycle through these) - RGB values
    private static readonly double[][] ContainerColors = new double[][]
    {
        new[] { 0.3, 0.5, 1.0 },   // Blue
        new[] { 0.3, 0.9, 0.4 },   // Green
        new[] { 1.0, 0.7, 0.2 },   // Orange
        new[] { 1.0, 0.3, 0.5 },   // Pink
        new[] { 0.7, 0.4, 1.0 },   // Purple
        new[] { 0.2, 0.9, 0.9 },   // Cyan
        new[] { 0.9, 0.9, 0.2 },   // Yellow
        new[] { 1.0, 0.5, 0.3 },   // Coral
    };

    // Sort mode dropdown options
    private static readonly string[] SortModeNames = { "None", "A-Z", "Category", "Material", "Spoilage" };

    public GuiDialogStorageBrowser(
        ICoreClientAPI capi,
        SortedInventoryView sortedInventory,
        List<BlockEntityContainer> containers,
        Action<SortMode> onSortModeChanged = null,
        Action<IEnumerable<BlockEntityContainer>> onQuickStack = null)
        : base(capi)
    {
        _capi = capi;
        _sortedInventory = sortedInventory;
        _containers = containers;
        _onSortModeChanged = onSortModeChanged;
        _onQuickStack = onQuickStack;

        // Make dialog movable by default (set initial position if none stored)
        if (_capi.Gui.GetDialogPosition(DialogName) == null)
        {
            // Calculate approximate dialog size for centering
            int totalSlots = _sortedInventory.Count;
            int totalRows = Math.Max(1, (int)Math.Ceiling(totalSlots / (float)Cols));
            int visibleRows = Math.Max(1, Math.Min(totalRows, MaxVisibleRows));
            bool needsScrollbar = totalRows > visibleRows;

            double pad = GuiElementItemSlotGrid.unscaledSlotPadding;
            double slotSize = GuiElementPassiveItemSlot.unscaledSlotSize;
            double elemToDlgPad = GuiStyle.ElementToDialogPadding;
            double titleBarHeight = 25;
            double searchBoxHeight = 30;

            double gridWidth = (slotSize + pad) * Cols;
            double gridHeight = (slotSize + pad) * visibleRows;
            double scrollbarWidth = needsScrollbar ? 20 : 0;

            double dialogWidth = gridWidth + 12 + elemToDlgPad * 2 + scrollbarWidth;
            double dialogHeight = titleBarHeight + searchBoxHeight + 8 + gridHeight + 12 + elemToDlgPad * 2;

            int x = (int)((_capi.Render.FrameWidth - dialogWidth * RuntimeEnv.GUIScale) / 2 / RuntimeEnv.GUIScale);
            int y = (int)((_capi.Render.FrameHeight - dialogHeight * RuntimeEnv.GUIScale) / 2 / RuntimeEnv.GUIScale);
            _capi.Gui.SetDialogPosition(DialogName, new Vec2i(x, y));
        }

        ComposeDialog();
    }

    private void ComposeDialog()
    {
        int totalSlots = _sortedInventory.Count;
        int totalRows = Math.Max(1, (int)Math.Ceiling(totalSlots / (float)Cols));
        int visibleRows = Math.Max(1, Math.Min(totalRows, MaxVisibleRows));
        bool needsScrollbar = totalRows > visibleRows;

        double pad = GuiElementItemSlotGrid.unscaledSlotPadding;
        double slotSize = GuiElementPassiveItemSlot.unscaledSlotSize;
        double elemToDlgPad = GuiStyle.ElementToDialogPadding;

        // Search box and sort dropdown dimensions
        double controlRowHeight = 30;
        double gridWidth = (slotSize + pad) * Cols;
        double dropdownWidth = 90;
        double quickStackWidth = 100;
        double searchBoxWidth = gridWidth + 12 - dropdownWidth - quickStackWidth - 16; // Leave room for dropdown and button

        // Background bounds - child elements will be positioned relative to this
        ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(elemToDlgPad);
        bgBounds.BothSizing = ElementSizing.FitToChildren;

        // Title bar height
        double titleBarHeight = 25;

        // Search box bounds - below title bar
        ElementBounds searchBounds = ElementBounds.Fixed(0, titleBarHeight, searchBoxWidth, controlRowHeight);

        // Sort dropdown bounds - to the right of search box
        ElementBounds sortDropdownBounds = ElementBounds.Fixed(searchBoxWidth + 8, titleBarHeight, dropdownWidth, controlRowHeight);

        // Quick stack button bounds - to the right of the sort dropdown
        ElementBounds quickStackBounds = ElementBounds.Fixed(searchBoxWidth + dropdownWidth + 16, titleBarHeight, quickStackWidth, controlRowHeight);

        // Slot grid bounds - positioned below search box
        ElementBounds slotGridBounds = ElementStdBounds.SlotGrid(EnumDialogArea.None, pad, titleBarHeight + controlRowHeight + 8 + pad, Cols, visibleRows);

        // Full grid bounds - for scrolling (total height)
        ElementBounds fullGridBounds = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, 0, Cols, totalRows);

        // Inset bounds around slot grid
        ElementBounds insetBounds = slotGridBounds.ForkBoundingParent(6, 6, 6, 6);
        _insetBounds = insetBounds; // Store for scissor clipping

        string title = Lang.Get($"{PackratModSystem.ModId}:browser-title");
        string searchPlaceholder = Lang.Get($"{PackratModSystem.ModId}:search-placeholder");

        ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog
            .WithAlignment(EnumDialogArea.CenterMiddle);

        // Build the composer - scrollbar branch uses clipping, non-scrollbar doesn't
        var composer = _capi.Gui
            .CreateCompo(DialogName, dialogBounds)
            .AddShadedDialogBG(bgBounds)
            .AddDialogTitleBar(title, OnTitleBarClose)
            .BeginChildElements(bgBounds)
                .AddTextInput(searchBounds, OnSearchTextChanged, CairoFont.WhiteSmallText(), "searchbox")
                .AddDropDown(SortModeNames, SortModeNames, (int)_sortedInventory.SortMode, OnSortModeSelected, sortDropdownBounds, "sortdropdown")
                .AddSmallButton(Lang.Get($"{PackratModSystem.ModId}:quickstack"), OnQuickStackClicked, quickStackBounds, EnumButtonStyle.Small, "quickstack")
                .AddAutoSizeHoverText(Lang.Get($"{PackratModSystem.ModId}:quickstack-tooltip"), CairoFont.WhiteSmallText(), 250, quickStackBounds.FlatCopy())
                .AddInset(insetBounds);

        if (needsScrollbar)
        {
            ElementBounds clippingBounds = slotGridBounds.CopyOffsetedSibling();
            clippingBounds.fixedHeight -= 3;
            ElementBounds scrollbarBounds = ElementStdBounds.VerticalScrollbar(insetBounds);
            ElementBounds outlineBounds = fullGridBounds.CopyOffsetedSibling();

            composer
                .AddVerticalScrollbar(OnScrollbarNewValue, scrollbarBounds, "scrollbar")
                .BeginClip(clippingBounds)
                    .AddItemSlotGrid(_sortedInventory, DoSendPacket, Cols, fullGridBounds, "slotgrid")
                    .AddDynamicCustomDraw(outlineBounds, DrawContainerOutlines, "outlines")
                .EndClip();
        }
        else
        {
            ElementBounds outlineBounds = slotGridBounds.CopyOffsetedSibling();

            composer
                .AddItemSlotGrid(_sortedInventory, DoSendPacket, Cols, slotGridBounds, "slotgrid")
                .AddDynamicCustomDraw(outlineBounds, DrawContainerOutlines, "outlines");
        }

        SingleComposer = composer.EndChildElements().Compose();

        if (needsScrollbar)
        {
            SingleComposer.GetScrollbar("scrollbar").SetHeights(
                (float)slotGridBounds.fixedHeight,
                (float)(fullGridBounds.fixedHeight + pad)
            );
        }

        var searchBox = SingleComposer.GetTextInput("searchbox");
        searchBox.SetPlaceHolderText(searchPlaceholder);

        // Restore search text if we have one (happens during recompose)
        if (!string.IsNullOrEmpty(_searchFilter))
        {
            searchBox.SetValue(_searchFilter);
        }

        // Restore focus state from before recompose
        if (_searchHadFocus)
        {
            searchBox.OnFocusGained();
            _searchHadFocus = false; // Reset for next time
        }
        else
        {
            SingleComposer.UnfocusOwnElements();
        }

        _composedSlots.Clear();
        for (int i = 0; i < totalSlots; i++)
            _composedSlots.Add(_sortedInventory[i]);
    }

    private bool SlotsChangedSinceCompose()
    {
        int count = _sortedInventory.Count;
        if (count != _composedSlots.Count) return true;

        for (int i = 0; i < count; i++)
        {
            if (!ReferenceEquals(_sortedInventory[i], _composedSlots[i])) return true;
        }

        return false;
    }

    private bool OnQuickStackClicked()
    {
        _onQuickStack?.Invoke(_containers);
        return true;
    }

    private void OnSortModeSelected(string code, bool selected)
    {
        int index = Array.IndexOf(SortModeNames, code);
        if (index < 0) return;

        var newMode = (SortMode)index;
        if (newMode == _sortedInventory.SortMode) return;

        _sortedInventory.SortMode = newMode;
        _onSortModeChanged?.Invoke(newMode);

        // Recompose the dialog since slot count may have changed
        ComposeDialog();
    }

    private void DrawContainerOutlines(Context ctx, ImageSurface surface, ElementBounds currentBounds)
    {
        // Skip container outlines when sorting or filtering is active
        if (_sortedInventory.IsSorting || _sortedInventory.IsFiltering) return;

        double pad = GuiElementItemSlotGrid.unscaledSlotPadding;
        double slotSize = GuiElementPassiveItemSlot.unscaledSlotSize;
        double cellSize = slotSize + pad;

        // Scale for current GUI scale
        double scale = RuntimeEnv.GUIScale;
        cellSize *= scale;

        int colorIndex = 0;
        foreach (var (startIndex, count) in _sortedInventory.Underlying.ContainerBoundaries)
        {
            var color = ContainerColors[colorIndex % ContainerColors.Length];

            // Calculate the bounding rectangle for this container's slots
            int startRow = startIndex / Cols;
            int startCol = startIndex % Cols;
            int endIndex = startIndex + count - 1;
            int endRow = endIndex / Cols;
            int endCol = endIndex % Cols;

            // Draw a colored background for each row segment of this container
            for (int row = startRow; row <= endRow; row++)
            {
                int rowStartCol = (row == startRow) ? startCol : 0;
                int rowEndCol = (row == endRow) ? endCol : Cols - 1;

                // Only draw if there are slots in this row
                int slotsInRow = rowEndCol - rowStartCol + 1;
                if (slotsInRow <= 0) continue;

                double x = rowStartCol * cellSize;
                double y = row * cellSize;
                double width = slotsInRow * cellSize;
                double height = cellSize;

                double radius = 6 * scale;

                // Draw filled background only
                ctx.SetSourceRGBA(color[0], color[1], color[2], 0.25);
                DrawRoundedRectangle(ctx, x, y, width, height, radius);
                ctx.Fill();
            }

            colorIndex++;
        }
    }

    private void DrawRoundedRectangle(Context ctx, double x, double y, double width, double height, double radius)
    {
        ctx.MoveTo(x + radius, y);
        ctx.LineTo(x + width - radius, y);
        ctx.Arc(x + width - radius, y + radius, radius, -Math.PI / 2, 0);
        ctx.LineTo(x + width, y + height - radius);
        ctx.Arc(x + width - radius, y + height - radius, radius, 0, Math.PI / 2);
        ctx.LineTo(x + radius, y + height);
        ctx.Arc(x + radius, y + height - radius, radius, Math.PI / 2, Math.PI);
        ctx.LineTo(x, y + radius);
        ctx.Arc(x + radius, y + radius, radius, Math.PI, 3 * Math.PI / 2);
        ctx.ClosePath();
    }

    private void OnTitleBarClose()
    {
        TryClose();
    }

    private void OnScrollbarNewValue(float value)
    {
        var slotGrid = SingleComposer.GetSlotGrid("slotgrid");
        if (slotGrid != null)
        {
            slotGrid.Bounds.fixedY = 3 - value;
            slotGrid.Bounds.CalcWorldBounds();
        }

        // Also move the outlines with the grid
        var outlines = SingleComposer.GetCustomDraw("outlines");
        if (outlines != null)
        {
            outlines.Bounds.fixedY = 3 - value;
            outlines.Bounds.CalcWorldBounds();
            outlines.Redraw();
        }
    }

    private void OnSearchTextChanged(string text)
    {
        _searchFilter = text?.Trim().ToLowerInvariant() ?? "";

        _matchedMaterials.Clear();
        _matchedFoodCategories.Clear();

        if (!string.IsNullOrEmpty(_searchFilter))
        {
            // Cache which EnumBlockMaterial values match the filter
            foreach (EnumBlockMaterial material in Enum.GetValues(typeof(EnumBlockMaterial)))
            {
                if (material.ToString().ToLowerInvariant().Contains(_searchFilter))
                    _matchedMaterials.Add(material);
            }

            // Cache which EnumFoodCategory values match the filter
            foreach (EnumFoodCategory category in Enum.GetValues(typeof(EnumFoodCategory)))
            {
                if (category.ToString().ToLowerInvariant().Contains(_searchFilter))
                    _matchedFoodCategories.Add(category);
            }

            // Set filter predicate to filter the inventory view
            _sortedInventory.FilterPredicate = SlotMatchesFilterPredicate;
        }
        else
        {
            // Clear the filter
            _sortedInventory.FilterPredicate = null;
        }
    }

    /// <summary>
    /// Filter predicate for SortedInventoryView - receives underlying slot index and slot.
    /// </summary>
    private bool SlotMatchesFilterPredicate(int underlyingIndex, ItemSlot slot)
    {
        if (string.IsNullOrEmpty(_searchFilter)) return true;

        if (slot?.Itemstack == null)
        {
            // For empty crate slots, check the template item
            if (_sortedInventory.Underlying.IsSlotInCrate(underlyingIndex))
            {
                var templateItem = _sortedInventory.Underlying.GetCrateTemplateItem(underlyingIndex);
                if (templateItem != null)
                {
                    return ItemMatchesFilter(templateItem.Collectible, templateItem.GetName());
                }
            }
            return false;
        }

        return ItemMatchesFilter(slot.Itemstack.Collectible, slot.Itemstack.GetName());
    }

    /// <summary>
    /// Check if a collectible matches the search filter by name, variants, code parts, or food category.
    /// </summary>
    private bool ItemMatchesFilter(CollectibleObject collectible, string itemName)
    {
        // Check item name
        if (itemName.ToLowerInvariant().Contains(_searchFilter))
            return true;

        // Check block material (for blocks)
        if (collectible is Block block && _matchedMaterials.Count > 0)
        {
            if (_matchedMaterials.Contains(block.BlockMaterial))
                return true;
        }

        // Check food category
        if (collectible.NutritionProps != null && _matchedFoodCategories.Count > 0)
        {
            if (_matchedFoodCategories.Contains(collectible.NutritionProps.FoodCategory))
                return true;
        }

        return false;
    }

    private void DoSendPacket(object packet)
    {
        _capi.Network.SendPacketClient(packet);
    }

    public override bool TryOpen(bool withFocus) => !_disposed && base.TryOpen(withFocus);

    public override bool TryClose()
    {
        if (_disposed) return false;
        if (!base.TryClose()) return false;

        // Not now: TryClose is reached from inside the engine's own mouse and key
        // dispatch, which goes on to this dialog's other elements after it returns
        _capi.Event.EnqueueMainThreadTask(Dispose, "packrat-browser-dispose");
        return true;
    }

    /// <summary>
    /// Releases the dialog without closing it. The engine disposes dialogs when a world
    /// is left but does not clear their opened flag, and closing one then would send
    /// packets and play a sound into a world that is already gone.
    /// </summary>
    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        opened = false;
        focused = false;
        _sortedInventory.Dispose();
        base.Dispose();
    }

    public override void OnGuiOpened()
    {
        base.OnGuiOpened();
        _capi.World.PlaySoundAt(new AssetLocation("sounds/block/chestopen"), _capi.World.Player.Entity);
    }

    public override void OnGuiClosed()
    {
        base.OnGuiClosed();

        var player = _capi.World.Player;

        foreach (var container in _containers)
        {
            if (container?.Inventory != null && container.Inventory.HasOpened(player))
            {
                _capi.Network.SendPacketClient(container.Inventory.Close(player));
                player.InventoryManager.CloseInventory(container.Inventory);

                // Send BlockEntity close packet for containers with lids so server broadcasts
                // the lid state change to all clients
                if (container is BlockEntityOpenableContainer)
                {
                    _capi.Network.SendBlockEntityPacket(container.Pos, (int)EnumBlockEntityPacketId.Close, null);
                }
            }
        }

        _capi.World.PlaySoundAt(new AssetLocation("sounds/block/chestclose"), player.Entity);
    }

    public override void OnKeyDown(KeyEvent args)
    {
        // Focus search box on /
        if (args.KeyCode == (int)GlKeys.Slash)
        {
            var searchBox = SingleComposer?.GetTextInput("searchbox");
            if (searchBox != null && !searchBox.HasFocus)
            {
                SingleComposer.UnfocusOwnElements();
                searchBox.OnFocusGained();
                _suppressNextKeyPress = true;
                args.Handled = true;
                return;
            }
        }

        base.OnKeyDown(args);
    }

    public override void OnKeyPress(KeyEvent args)
    {
        if (_suppressNextKeyPress)
        {
            _suppressNextKeyPress = false;
            args.Handled = true;
            return;
        }

        base.OnKeyPress(args);
    }

    public override void OnRenderGUI(float deltaTime)
    {
        base.OnRenderGUI(deltaTime);

        if (SlotsChangedSinceCompose())
        {
            // Save scroll position and search focus before recomposing
            var scrollbar = SingleComposer?.GetScrollbar("scrollbar");
            _savedScrollPosition = scrollbar?.CurrentYPosition ?? 0f;
            _searchHadFocus = SingleComposer?.GetTextInput("searchbox")?.HasFocus ?? false;

            ComposeDialog();

            // Restore scroll position after recomposing
            scrollbar = SingleComposer?.GetScrollbar("scrollbar");
            if (scrollbar != null && _savedScrollPosition > 0)
            {
                scrollbar.CurrentYPosition = _savedScrollPosition;
                OnScrollbarNewValue(_savedScrollPosition);
            }

            return; // Skip rest of rendering this frame, will render properly next frame
        }

        var slotGrid = SingleComposer?.GetSlotGrid("slotgrid");
        if (slotGrid == null) return;

        double pad = GuiElementItemSlotGrid.unscaledSlotPadding;
        double slotSize = GuiElementPassiveItemSlot.unscaledSlotSize;
        double cellSize = slotSize + pad;
        double scale = RuntimeEnv.GUIScale;
        cellSize *= scale;
        slotSize *= scale;

        // The slot grid's absX/absY already include scroll offset (via fixedY modification)
        double gridX = slotGrid.Bounds.absX;
        double gridY = slotGrid.Bounds.absY;

        // Use inset bounds for visibility check
        double visibleTop = _insetBounds?.absY ?? double.MinValue;
        double visibleBottom = _insetBounds != null ? _insetBounds.absY + _insetBounds.OuterHeight : double.MaxValue;

        // Render ghost items for empty crate slots (only when NOT sorting and NOT filtering)
        if (!_sortedInventory.IsSorting && !_sortedInventory.IsFiltering)
        {
            // Light ghost effect - ~15% opacity white
            int ghostColor = (40 << 24) | (255 << 16) | (255 << 8) | 255;

            for (int i = 0; i < _sortedInventory.Count; i++)
            {
                var slot = _sortedInventory[i];

                // Only render ghost for empty crate slots
                if (slot?.Itemstack != null) continue;
                if (!_sortedInventory.Underlying.IsSlotInCrate(i)) continue;

                var templateItem = _sortedInventory.Underlying.GetCrateTemplateItem(i);
                if (templateItem == null) continue;

                // Calculate slot position (gridY already has scroll applied)
                int row = i / Cols;
                int col = i % Cols;
                double slotX = gridX + col * cellSize + pad * scale / 2;
                double slotY = gridY + row * cellSize + pad * scale / 2;

                // Skip if outside visible clip area
                if (slotY + slotSize < visibleTop || slotY > visibleBottom) continue;

                // Render the ghost item using the standard item size
                double itemSize = GuiElementPassiveItemSlot.unscaledItemSize * scale;
                _capi.Render.RenderItemstackToGui(
                    new DummySlot(templateItem),
                    slotX + slotSize / 2,
                    slotY + slotSize / 2,
                    100, // z-depth
                    (float)itemSize,
                    ghostColor,
                    shading: true,
                    rotate: false,
                    showStackSize: false
                );
            }
        }
    }
}
