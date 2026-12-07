package io.github.richasy.rodel.ai;

import net.minecraft.client.gui.screens.Screen;

/** Runtime-conditional bridge to Rodel UI SDK; keeps all Rodel classes unloaded when absent. */
final class RodelAiUiBridge {
    private static final boolean AVAILABLE = detectRuntime();

    private RodelAiUiBridge() {}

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
            RodelAiUiSupport.registerExtensions();
        }
    }

    static AiChatScreen createChatScreen(Screen parent, AiController controller) {
        return AVAILABLE ? RodelAiUiSupport.createChatScreen(parent, controller) : null;
    }

    static AiClientConfig createConfigScreen(Screen parent) {
        return AVAILABLE ? RodelAiUiSupport.createConfigScreen(parent) : null;
    }
}
