package io.github.richasy.rodel.ai;

import io.github.richasy.rodel.ui.core.scene.IconId;
import io.github.richasy.rodel.ui.mc.api.RodelUiExtensions;
import net.minecraft.client.gui.screens.Screen;
import net.minecraft.network.chat.Component;

/** Registers Rodel AI's pause drawer and chat keep-open extensions with Rodel UI runtime. */
final class RodelAiUiSupport {
    private RodelAiUiSupport() {}

    static void registerExtensions() {
        RodelUiExtensions.registerPauseAction(
            RodelUiExtensions.PauseMenuAction.of(
                "rodel-ai-assistant",
                () -> Component.translatable("rai.title"),
                IconId.SPARKLE,
                mc -> mc != null && mc.level != null,
                null,
                parent -> AiClientHooks.CONTROLLER.open(parent)
            )
        );
        RodelUiExtensions.registerChatKeepOpenPredicate("rodel-ai-commands", raw -> {
            String command = raw.strip();
            return command.equals("/rai")
                || command.startsWith("/rai ")
                || command.startsWith("/rai_decide ")
                || command.equals("/rai_new");
        });
    }

    static AiChatScreen createChatScreen(Screen parent, AiController controller) {
        return new RodelAiChatScreen(parent, controller);
    }

    static AiClientConfig createConfigScreen(Screen parent) {
        return new RodelAiConfigScreen(parent);
    }
}
