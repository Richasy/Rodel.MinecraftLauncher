package io.github.richasy.bettertools.client;

import io.github.richasy.bettertools.CubeTooltip;
import net.minecraft.client.gui.Font;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.gui.screens.Screen;
import net.minecraft.core.NonNullList;
import net.minecraft.world.item.ItemStack;

/** No-op bridge compiled for non-26.3 and Forge targets without Rodel UI SDK. */
final class BetterToolsRodelBridge {
    private BetterToolsRodelBridge() {}

    static boolean isAvailable() { return false; }
    static int tooltipWidth(CubeTooltip preview, NonNullList<ItemStack> items, Font font) { return 0; }
    static int tooltipHeight(CubeTooltip preview, NonNullList<ItemStack> items) { return 0; }
    static void extractTooltip(CubeTooltip preview, NonNullList<ItemStack> items, Font font, int x, int y, GuiGraphicsExtractor graphics) {}
    static CubeClientConfig createConfigScreen(Screen parent) { return null; }
}
