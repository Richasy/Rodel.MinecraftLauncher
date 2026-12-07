package io.github.richasy.rodel.ai;

import net.minecraft.client.gui.screens.Screen;

/** No-op bridge compiled for non-26.3 and Forge targets without Rodel UI SDK. */
final class RodelAiUiBridge {
    private RodelAiUiBridge() {}

    static boolean isAvailable() { return false; }
    static boolean handlesPauseScreen(Screen screen) { return false; }
    static void registerExtensions() {}
    static AiChatScreen createChatScreen(Screen parent, AiController controller) { return null; }
    static AiClientConfig createConfigScreen(Screen parent) { return null; }
}
