package dev.richasy.worldreroll;

import net.minecraft.client.gui.screens.Screen;
import net.minecraft.network.chat.Component;

/** Runtime-conditional bridge to Rodel UI SDK; keeps all Rodel classes unloaded when absent. */
final class WorldRerollRodelBridge {
    private static final boolean AVAILABLE = detectRuntime();

    private WorldRerollRodelBridge() {}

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

    static boolean handlesPauseScreen(Screen screen) {
        return AVAILABLE
            && screen != null
            && "io.github.richasy.rodel.ui.mc.adapter.RodelPauseScreen".equals(screen.getClass().getName());
    }

    static void registerExtensions() {
        if (AVAILABLE) {
            dev.richasy.worldreroll.rodelui.RodelWorldRerollSupport.registerExtensions();
        }
    }

    static RerollSettingsScreen createSettingsScreen(Screen parent) {
        return AVAILABLE ? dev.richasy.worldreroll.rodelui.RodelWorldRerollSupport.createSettingsScreen(parent) : null;
    }

    static RerollConfirmScreen createConfirmScreen(
        Screen parent,
        RerollLook look,
        Component title,
        Component message,
        String acceptKey,
        String cancelKey,
        Runnable accept
    ) {
        return AVAILABLE
            ? dev.richasy.worldreroll.rodelui.RodelWorldRerollSupport.createConfirmScreen(
                parent, look, title, message, acceptKey, cancelKey, accept
            )
            : null;
    }

    static RerollFailureScreen createFailureScreen(
        Screen parent,
        Runnable retry,
        Runnable back,
        Runnable abandon
    ) {
        return AVAILABLE
            ? dev.richasy.worldreroll.rodelui.RodelWorldRerollSupport.createFailureScreen(parent, retry, back, abandon)
            : null;
    }

    static VillageProgressScreen createProgressScreen(Component message, Runnable cancel) {
        return AVAILABLE
            ? dev.richasy.worldreroll.rodelui.RodelWorldRerollSupport.createProgressScreen(message, cancel)
            : null;
    }

    static RerollClientConfig createConfigScreen(Screen parent) {
        return AVAILABLE
            ? dev.richasy.worldreroll.rodelui.RodelWorldRerollSupport.createConfigScreen(parent)
            : null;
    }
}
