package dev.richasy.worldreroll;

import net.minecraft.client.gui.screens.Screen;
import net.minecraft.network.chat.Component;

/** No-op bridge compiled for non-26.3 and Forge targets without Rodel UI SDK. */
final class WorldRerollRodelBridge {
    private WorldRerollRodelBridge() {}

    static boolean isAvailable() { return false; }
    static boolean handlesPauseScreen(Screen screen) { return false; }
    static void registerExtensions() {}
    static RerollSettingsScreen createSettingsScreen(Screen parent) { return null; }
    static RerollConfirmScreen createConfirmScreen(
        Screen parent, RerollLook look, Component title, Component message,
        String acceptKey, String cancelKey, Runnable accept
    ) { return null; }
    static RerollFailureScreen createFailureScreen(Screen parent, Runnable retry, Runnable back, Runnable abandon) { return null; }
    static VillageProgressScreen createProgressScreen(Component message, Runnable cancel) { return null; }
    static RerollClientConfig createConfigScreen(Screen parent) { return null; }
}
