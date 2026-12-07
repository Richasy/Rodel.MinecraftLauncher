package io.github.richasy.bettertools.client;

import io.github.richasy.bettertools.CubeTooltip;
import net.minecraft.client.gui.Font;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.gui.screens.Screen;
import net.minecraft.core.NonNullList;
import net.minecraft.world.item.ItemStack;

/** Runtime-conditional bridge to Rodel UI SDK; keeps all Rodel classes unloaded when absent. */
final class BetterToolsRodelBridge {
    private static final boolean AVAILABLE = detectRuntime();

    private BetterToolsRodelBridge() {}

    private static boolean detectRuntime() {
        try {
            Class<?> loaderClass = Class.forName("net.fabricmc.loader.api.FabricLoader");
            Object loader = loaderClass.getMethod("getInstance").invoke(null);
            return Boolean.TRUE.equals(
                loaderClass.getMethod("isModLoaded", String.class).invoke(loader, "rodel_ui_runtime")
            );
        } catch (Throwable ignored) {
            return false;
        }
    }

    static boolean isAvailable() {
        return AVAILABLE;
    }

    static int tooltipWidth(CubeTooltip preview, NonNullList<ItemStack> items, Font font) {
        return io.github.richasy.bettertools.client.rodelui.RodelCubeTooltipRenderer.getWidth(preview, items, font);
    }

    static int tooltipHeight(CubeTooltip preview, NonNullList<ItemStack> items) {
        return io.github.richasy.bettertools.client.rodelui.RodelCubeTooltipRenderer.getHeight(preview, items);
    }

    static void extractTooltip(
        CubeTooltip preview,
        NonNullList<ItemStack> items,
        Font font,
        int x,
        int y,
        GuiGraphicsExtractor graphics
    ) {
        io.github.richasy.bettertools.client.rodelui.RodelCubeTooltipRenderer.render(preview, items, font, x, y, graphics);
    }

    static CubeClientConfig createConfigScreen(Screen parent) {
        return AVAILABLE
            ? io.github.richasy.bettertools.client.rodelui.RodelCubeTooltipRenderer.createConfigScreen(parent)
            : null;
    }
}
