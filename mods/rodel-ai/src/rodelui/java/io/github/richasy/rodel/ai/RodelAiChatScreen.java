package io.github.richasy.rodel.ai;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.mojang.blaze3d.platform.InputConstants;
import io.github.richasy.rodel.ui.core.layout.FlexAlign;
import io.github.richasy.rodel.ui.core.layout.Justify;
import io.github.richasy.rodel.ui.core.scene.FontRole;
import io.github.richasy.rodel.ui.core.scene.IconId;
import io.github.richasy.rodel.ui.core.scene.SurfaceOrnamentPayload;
import io.github.richasy.rodel.ui.core.theme.ColorUtil;
import io.github.richasy.rodel.ui.core.theme.RodelThemes;
import io.github.richasy.rodel.ui.core.widget.Badge;
import io.github.richasy.rodel.ui.core.widget.BevelButton;
import io.github.richasy.rodel.ui.core.widget.Box;
import io.github.richasy.rodel.ui.core.widget.EditorialButton;
import io.github.richasy.rodel.ui.core.widget.EditorialButton.Variant;
import io.github.richasy.rodel.ui.core.widget.InfoBar;
import io.github.richasy.rodel.ui.core.widget.ScrollArea;
import io.github.richasy.rodel.ui.core.widget.SurfacePanel;
import io.github.richasy.rodel.ui.core.widget.TextArea;
import io.github.richasy.rodel.ui.core.widget.Ui;
import io.github.richasy.rodel.ui.mc.api.RodelScreenHost;
import io.github.richasy.rodel.ui.mc.config.RodelUiConfig;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.gui.screens.ConfirmScreen;
import net.minecraft.client.gui.screens.Screen;
import net.minecraft.client.input.CharacterEvent;
import net.minecraft.client.input.KeyEvent;
import net.minecraft.client.input.MouseButtonEvent;
import net.minecraft.client.input.PreeditEvent;
import net.minecraft.network.chat.Component;

import java.util.List;
import java.util.Objects;

/**
 * Right-docked frosted Rodel UI presentation for Rodel AI's in-game assistant drawer,
 * using {@link TextArea} for native SDL 3.4 CJK IME input while leaving the live world visible.
 */
final class RodelAiChatScreen extends AiChatScreen {
    private final RodelScreenHost host = new RodelScreenHost();

    private ScrollArea transcriptScroll;
    private Box transcriptContent;
    private Box confirmationHost;
    private Box footerActionsHost;
    private Box statusRowHost;
    private BevelButton latestButton;
    private TextArea composer;
    private EditorialButton sendButton;
    private BevelButton stopButton;
    private BevelButton newChatButton;

    private boolean followTail = true;
    private boolean showDetails;
    private int lastRevision = Integer.MIN_VALUE;
    private boolean lastBusy;
    private boolean lastDetails;
    private boolean lastPaused;
    private boolean lastHasOlder;
    private String lastWaitingKey = "";
    private String lastErrorText = "";
    private boolean syncingComposer;

    RodelAiChatScreen(Screen parent, AiController controller) {
        super(parent, controller);
    }

    @Override
    protected void init() {
        host.bindMinecraft(minecraft);
        float w = Math.max(1f, width / RodelScreenHost.DESIGN_SCALE);
        float h = Math.max(1f, height / RodelScreenHost.DESIGN_SCALE);
        Box tree = compose(w, h);
        host.attachTree(tree, host.resolveTheme(minecraft, RodelUiConfig.get().preferredThemeMode()), w, h);
        host.uiRoot().focus(composer);
        forceSyncState();
    }

    private Box compose(float logicalWidth, float logicalHeight) {
        boolean compact = logicalWidth < 760f;
        float margin = compact ? 10f : 18f;
        float drawerW = compact
            ? Math.max(320f, logicalWidth - margin * 2f)
            : Math.max(440f, Math.min(560f, Math.round(logicalWidth * 0.44f)));

        Box iconBadge = Ui.box()
            .size(32f, 32f)
            .shrink(0f)
            .alignItems(FlexAlign.CENTER)
            .justifyContent(Justify.CENTER)
            .background(t -> t.isHighContrast() ? t.surface() : ColorUtil.withAlpha(aiAccentPrimary(t), t.isLight() ? 0.14f : 0.20f))
            .border(1f, t -> t.isHighContrast() ? t.primary() : ColorUtil.withAlpha(aiAccentPrimary(t), 0.50f))
            .children(Ui.icon(IconId.SPARKLE).iconSize(16f).color(RodelAiChatScreen::aiAccentPrimary));

        newChatButton = Ui.subtleButton(Component.translatable("rai.new").getString())
            .id("rai-new-chat")
            .leadingIcon(IconId.ADD)
            .height(30f)
            .fontSize(12.5f)
            .horizontalPadding(10f)
            .onClick(this::requestNewChat);

        BevelButton closeButton = Ui.iconButton(IconId.CLOSE, Component.translatable("rai.close.panel").getString())
            .id("rai-close")
            .subtle()
            .size(30f, 30f)
            .iconSize(15f)
            .onClick(this::onClose);

        Box headerTop = Ui.row()
            .widthPercent(1f)
            .shrink(0f)
            .gap(8f)
            .alignItems(FlexAlign.CENTER)
            .children(
                iconBadge,
                Ui.label(getTitle().getString())
                    .fontRole(FontRole.UI_BOLD)
                    .fontSize(16.5f)
                    .grow(1f)
                    .minWidth(0f),
                newChatButton,
                closeButton
            );

        statusRowHost = Ui.row()
            .id("rai-status-row")
            .widthPercent(1f)
            .shrink(0f)
            .wrap()
            .gap(6f)
            .alignItems(FlexAlign.CENTER);

        Box header = Ui.column()
            .widthPercent(1f)
            .shrink(0f)
            .padding(16f, 14f, 16f, 10f)
            .gap(8f)
            .children(headerTop, statusRowHost);

        transcriptContent = Ui.column()
            .id("rai-transcript-content")
            .widthPercent(1f)
            .shrink(0f)
            .padding(16f, 12f, 16f, 12f)
            .gap(12f);

        transcriptScroll = Ui.scrollArea()
            .id("rai-transcript-scroll")
            .widthPercent(1f)
            .grow(1f)
            .minHeight(0f)
            .children(transcriptContent);

        latestButton = Ui.button(Component.translatable("rai.latest").getString())
            .id("rai-latest")
            .leadingIcon(IconId.ARROW_DOWN)
            .height(30f)
            .fontSize(12f)
            .horizontalPadding(12f)
            .visible(false)
            .onClick(() -> {
                followTail = true;
                scrollToTail();
                latestButton.visible(false);
            });

        Box latestOverlay = Ui.row()
            .widthPercent(1f)
            .shrink(0f)
            .justifyContent(Justify.CENTER)
            .padding(0f, 4f, 0f, 4f)
            .children(latestButton);

        confirmationHost = Ui.column()
            .id("rai-confirmation-host")
            .widthPercent(1f)
            .shrink(0f)
            .visible(false);

        composer = Ui.textArea(controller().draft())
            .id("rai-composer")
            .placeholder(Component.translatable("rai.input").getString())
            .maxLength(64000)
            .fontSize(13.5f)
            .widthPercent(1f)
            .minHeight(66f)
            .maxHeight(124f)
            .shrink(0f)
            .onChange(text -> {
                if (!syncingComposer) {
                    controller().draft(text);
                    updateActionButtonStates();
                }
            });

        sendButton = Ui.editorialButton(Component.translatable("rai.send").getString())
            .id("rai-send")
            .variant(Variant.PRIMARY_SOLID)
            .icon(IconId.ARROW_RIGHT)
            .height(34f)
            .minWidth(90f)
            .fontSize(13f)
            .onClick(this::submitMessage);

        stopButton = Ui.button(Component.translatable("rai.stop").getString())
            .id("rai-stop")
            .leadingIcon(IconId.CLOSE)
            .height(34f)
            .minWidth(84f)
            .fontSize(13f)
            .visible(false)
            .onClick(() -> controller().cancel());

        footerActionsHost = Ui.row()
            .id("rai-footer-actions")
            .widthPercent(1f)
            .shrink(0f)
            .gap(8f)
            .alignItems(FlexAlign.CENTER);

        Box composerBlock = Ui.column()
            .widthPercent(1f)
            .shrink(0f)
            .padding(16f, 10f, 16f, 14f)
            .gap(8f)
            .children(composer, footerActionsHost);

        SurfacePanel drawer = Ui.panel()
            .id("rai-drawer")
            .localBlur(true)
            .elevatedShadow(true)
            .ornament(SurfaceOrnamentPayload.MOTIF_CONSTELLATION_SPARK, SurfaceOrnamentPayload.ROLE_HERO)
            .ornamentColors(RodelAiChatScreen::aiAccentPrimary, RodelAiChatScreen::aiAccentSecondary)
            .ornamentIntensities(0.66f, 0.62f)
            .topCrownBar(true)
            .column()
            .width(drawerW)
            .heightPercent(1f)
            .children(
                header,
                hairline(),
                transcriptScroll,
                latestOverlay,
                confirmationHost,
                hairline(),
                composerBlock
            );

        return Ui.row()
            .id("rai-root")
            .fillSize()
            .justifyContent(Justify.END)
            .padding(margin, margin, margin, margin)
            .children(drawer);
    }

    private void forceSyncState() {
        lastRevision = Integer.MIN_VALUE;
        syncFromController();
    }

    private void syncFromController() {
        AiController ctrl = controller();
        if (composer != null && !composer.text().equals(ctrl.draft())) {
            syncingComposer = true;
            try {
                composer.text(ctrl.draft());
            } finally {
                syncingComposer = false;
            }
        }
        JsonObject waiting = ctrl.waiting();
        String waitingKey = waiting == null
            ? ""
            : AiController.text(waiting, "id") + ":" + AiController.text(waiting, "status")
                + ":" + waiting.has("confirmation") + ":" + waiting.has("question");
        String errText = ctrl.error() != null ? ctrl.error().getString() : "";
        boolean paused = minecraft != null && minecraft.isPaused();
        boolean changed = ctrl.revision() != lastRevision
            || ctrl.busy() != lastBusy
            || showDetails != lastDetails
            || paused != lastPaused
            || ctrl.hasOlder() != lastHasOlder
            || !Objects.equals(waitingKey, lastWaitingKey)
            || !Objects.equals(errText, lastErrorText);

        if (changed) {
            lastRevision = ctrl.revision();
            lastBusy = ctrl.busy();
            lastDetails = showDetails;
            lastPaused = paused;
            lastHasOlder = ctrl.hasOlder();
            lastWaitingKey = waitingKey;
            lastErrorText = errText;
            rebuildDynamicSections(waiting);
        }
        updateActionButtonStates();
        if (transcriptScroll != null && latestButton != null) {
            if (followTail) {
                scrollToTail();
                latestButton.visible(false);
            } else {
                boolean hasMoreBelow = transcriptScroll.maxScrollY() > 4f
                    && transcriptScroll.scrollY() < transcriptScroll.maxScrollY() - 8f;
                latestButton.visible(hasMoreBelow);
            }
        }
    }

    private void rebuildDynamicSections(JsonObject waiting) {
        AiController ctrl = controller();
        boolean enabled = !ctrl.busy();

        // 1. Status badges
        statusRowHost.clearChildren();
        String worldName = ctrl.worldName();
        if (!worldName.isBlank()) {
            statusRowHost.add(Ui.badge(worldName, Badge.Tone.NEUTRAL).icon(IconId.WORLD).fontSize(10.5f));
        }
        boolean paused = minecraft != null && minecraft.isPaused();
        statusRowHost.add(
            Ui.badge(
                Component.translatable(paused ? "rai.paused" : "rai.unpaused").getString(),
                paused ? Badge.Tone.ACCENT : Badge.Tone.WARNING
            ).fontSize(10.5f)
        );
        String modelLabel = ctrl.loaded()
            ? (ctrl.model().isBlank() ? Component.translatable("rai.error.model").getString() : ctrl.model())
            : Component.translatable("rai.status.connecting").getString();
        statusRowHost.add(
            Ui.badge(modelLabel, ctrl.loaded() && ctrl.modelAvailable() ? Badge.Tone.INFO : Badge.Tone.NEUTRAL)
                .fontSize(10.5f)
        );

        // 2. Transcript turns
        transcriptContent.clearChildren();
        if (ctrl.hasOlder()) {
            transcriptContent.add(
                Ui.row()
                    .widthPercent(1f)
                    .justifyContent(Justify.CENTER)
                    .children(
                        Ui.subtleButton(Component.translatable("rai.older").getString())
                            .id("rai-older")
                            .leadingIcon(IconId.ARROW_UP)
                            .enabled(enabled)
                            .height(30f)
                            .fontSize(12f)
                            .onClick(ctrl::older)
                    )
            );
        }

        List<JsonObject> turns = ctrl.turns();
        for (JsonObject turn : turns) {
            transcriptContent.add(buildTurnNode(turn, enabled));
        }

        if (ctrl.error() != null) {
            transcriptContent.add(noticeBanner(IconId.ERROR, ctrl.error().getString(), true));
        }

        if (turns.isEmpty() && ctrl.error() == null) {
            if (!ctrl.loaded()) {
                transcriptContent.add(
                    Ui.column()
                        .widthPercent(1f)
                        .padding(8f, 24f, 8f, 16f)
                        .gap(10f)
                        .children(
                            Ui.label(Component.translatable("rai.loading").getString())
                                .fontRole(FontRole.UI_SEMIBOLD)
                                .fontSize(13.5f)
                                .muted(),
                            Ui.indeterminateProgressBar().widthPercent(1f).height(5f)
                        )
                );
            } else if (!ctrl.modelAvailable()) {
                transcriptContent.add(
                    noticeBanner(IconId.WARNING, Component.translatable("rai.error.model").getString(), false)
                );
            } else {
                transcriptContent.add(
                    Ui.emptyState(
                        IconId.SPARKLE,
                        Component.translatable("rai.empty.title").getString(),
                        Component.translatable("rai.empty.description").getString()
                    ).widthPercent(1f)
                );
            }
        }

        // 3. Pending Confirmation Banner
        confirmationHost.clearChildren();
        boolean hasConfirmation = waiting != null && waiting.has("confirmation");
        confirmationHost.visible(hasConfirmation);
        if (hasConfirmation) {
            JsonObject pending = waiting.getAsJsonObject("confirmation");
            String opName = AiController.text(pending, "name");
            Box confirmBox = Ui.column()
                .widthPercent(1f)
                .shrink(0f)
                .padding(16f, 10f, 16f, 10f)
                .gap(8f)
                .background(t -> t.isHighContrast()
                    ? t.surface()
                    : ColorUtil.withAlpha(t.semantics().warning(), t.isLight() ? 0.12f : 0.16f))
                .border(1f, t -> t.semantics().warning())
                .children(
                    Ui.paragraph(Component.translatable("rai.confirm", opName).getString())
                        .fontRole(FontRole.UI_SEMIBOLD)
                        .fontSize(12.5f),
                    Ui.row()
                        .widthPercent(1f)
                        .gap(8f)
                        .alignItems(FlexAlign.CENTER)
                        .children(
                            Ui.accentButton(Component.translatable("rai.approve").getString())
                                .id("rai-approve")
                                .enabled(enabled)
                                .height(32f)
                                .fontSize(12.5f)
                                .horizontalPadding(12f)
                                .onClick(() -> ctrl.decide(true)),
                            Ui.criticalButton(Component.translatable("rai.reject").getString())
                                .id("rai-reject")
                                .enabled(enabled)
                                .height(32f)
                                .fontSize(12.5f)
                                .horizontalPadding(12f)
                                .onClick(() -> ctrl.decide(false)),
                            Ui.spacer(),
                            Ui.subtleButton(Component.translatable("rai.details").getString())
                                .id("rai-details")
                                .enabled(enabled)
                                .height(32f)
                                .fontSize(12.5f)
                                .horizontalPadding(10f)
                                .onClick(() -> {
                                    showDetails = !showDetails;
                                    syncFromController();
                                })
                        )
                );
            confirmationHost.add(confirmBox);
        }

        // 4. Footer controls bar
        footerActionsHost.clearChildren();
        boolean hasQuestion = waiting != null && waiting.has("question");
        if (ctrl.error() != null) {
            footerActionsHost.add(
                Ui.subtleButton(Component.translatable("rai.retry").getString())
                    .id("rai-retry")
                    .leadingIcon(IconId.REFRESH)
                    .enabled(enabled)
                    .height(34f)
                    .fontSize(12.5f)
                    .onClick(ctrl::retry)
            );
        } else if (hasQuestion) {
            footerActionsHost.add(
                Ui.subtleButton(Component.translatable("rai.skip").getString())
                    .id("rai-skip")
                    .enabled(enabled)
                    .height(34f)
                    .fontSize(12.5f)
                    .onClick(() -> ctrl.choose(null, true))
            );
        } else {
            footerActionsHost.add(
                Ui.label(Component.translatable(waiting == null ? "rai.input.help" : "rai.input.waiting").getString())
                    .fontSize(11.5f)
                    .muted()
                    .grow(1f)
                    .minWidth(0f)
            );
        }
        if (ctrl.error() != null || hasQuestion) {
            footerActionsHost.add(Ui.spacer());
        }
        footerActionsHost.add(stopButton);
        footerActionsHost.add(sendButton);
    }

    private Box buildTurnNode(JsonObject turn, boolean enabled) {
        AiController ctrl = controller();
        Box container = Ui.column()
            .widthPercent(1f)
            .shrink(0f)
            .gap(8f);

        // User bubble (right-aligned frosted card)
        String promptText = AiController.text(turn, "prompt");
        Box userBubble = Ui.column()
            .maxWidth(420f)
            .shrink(0f)
            .padding(12f, 9f, 12f, 9f)
            .gap(3f)
            .background(t -> t.isHighContrast()
                ? t.selectionSurface()
                : ColorUtil.withAlpha(t.primary(), t.isLight() ? 0.13f : 0.20f))
            .border(1f, t -> t.isHighContrast() ? t.focus() : ColorUtil.withAlpha(t.primary(), 0.42f))
            .children(
                Ui.label(Component.translatable("rai.you").getString())
                    .fontRole(FontRole.UI_SEMIBOLD)
                    .fontSize(10.5f)
                    .color(t -> t.primary()),
                Ui.paragraph(promptText)
                    .fontSize(13f)
            );
        container.add(
            Ui.row()
                .widthPercent(1f)
                .shrink(0f)
                .justifyContent(Justify.END)
                .children(userBubble)
        );

        // Assistant response card
        Box assistantCol = Ui.column()
            .widthPercent(1f)
            .shrink(0f)
            .padding(12f, 10f, 12f, 10f)
            .gap(6f)
            .background(t -> t.isHighContrast()
                ? t.surface()
                : ColorUtil.withAlpha(t.surfaceTopSheen(), t.isLight() ? 0.56f : 0.42f))
            .border(1f, t -> t.edge())
            .children(
                Ui.row()
                    .widthPercent(1f)
                    .gap(6f)
                    .alignItems(FlexAlign.CENTER)
                    .children(
                        Ui.icon(IconId.SPARKLE).iconSize(13f).color(t -> t.primary()),
                        Ui.label("Rodel AI")
                            .fontRole(FontRole.UI_SEMIBOLD)
                            .fontSize(11f)
                            .muted()
                    )
            );

        String answer = ctrl.answer(turn);
        if (!answer.isBlank()) {
            assistantCol.add(Ui.paragraph(answer).fontSize(13f));
        }

        String status = AiController.text(turn, "status");
        if (!turn.has("confirmation") && (!AiController.terminal(status) || answer.isBlank())) {
            assistantCol.add(
                Ui.label(Component.translatable("rai.status." + status).getString())
                    .fontRole(FontRole.UI_SEMIBOLD)
                    .fontSize(11.5f)
                    .muted()
            );
        }

        if (turn.has("error")) {
            assistantCol.add(noticeBanner(IconId.ERROR, AiController.errorText(turn.getAsJsonObject("error")), true));
        }

        if (turn.has("question")) {
            JsonObject question = turn.getAsJsonObject("question").getAsJsonObject("question");
            String qText = AiController.text(question, "question");
            if (!qText.isBlank()) {
                assistantCol.add(Ui.paragraph(qText).fontRole(FontRole.UI_SEMIBOLD).fontSize(13f));
            }
            JsonArray options = question.getAsJsonArray("options");
            for (JsonElement element : options) {
                JsonObject opt = element.getAsJsonObject();
                String optId = AiController.text(opt, "id");
                String optLabel = AiController.text(opt, "label");
                String optDesc = AiController.text(opt, "description");
                assistantCol.add(
                    Ui.button(optLabel)
                        .widthPercent(1f)
                        .height(34f)
                        .fontSize(12.5f)
                        .enabled(enabled)
                        .onClick(() -> ctrl.choose(optId, false))
                );
                if (!optDesc.isBlank()) {
                    assistantCol.add(Ui.paragraph(optDesc).fontSize(11.5f).muted());
                }
            }
        }

        if (turn.has("confirmation") && showDetails) {
            JsonObject confirmation = turn.getAsJsonObject("confirmation");
            if (confirmation.has("details")) {
                JsonObject review = confirmation.getAsJsonObject("details");
                assistantCol.add(Ui.paragraph(AiController.text(review, "text")).fontSize(11.5f).muted());
                if (review.has("hasMore") && review.get("hasMore").getAsBoolean()) {
                    assistantCol.add(
                        Ui.paragraph(Component.translatable("rai.details.more").getString())
                            .fontSize(11.5f)
                            .muted()
                    );
                }
            }
        }

        container.add(assistantCol);
        return container;
    }

    private void updateActionButtonStates() {
        AiController ctrl = controller();
        JsonObject waiting = ctrl.waiting();
        boolean confirmation = waiting != null && waiting.has("confirmation");
        boolean question = waiting != null && waiting.has("question");
        boolean running = waiting != null && !question;
        boolean enabled = !ctrl.busy();

        if (newChatButton != null) {
            newChatButton.enabled(enabled);
        }
        if (sendButton != null) {
            sendButton.visible(!running);
            String draft = composer != null ? composer.text() : ctrl.draft();
            boolean canSend = enabled
                && (question || ctrl.modelAvailable())
                && !ctrl.retryPending()
                && !confirmation
                && (waiting == null || question)
                && !draft.isBlank();
            sendButton.enabled(canSend);
            sendButton.label(Component.translatable(question ? "rai.answer" : "rai.send").getString());
        }
        if (stopButton != null) {
            stopButton.visible(waiting != null);
            stopButton.enabled(enabled);
        }
    }

    private void submitMessage() {
        if (composer == null || sendButton == null || !sendButton.isVisible() || !sendButton.isEnabled()) {
            return;
        }
        String message = composer.text();
        if (message.isBlank()) {
            return;
        }
        AiController ctrl = controller();
        long submittedRevision = ctrl.draftRevision();
        followTail = true;
        ctrl.send(message, () -> {
            if (ctrl.draftRevision() == submittedRevision) {
                ctrl.draft("");
                if (composer != null && composer.text().equals(message)) {
                    syncingComposer = true;
                    try {
                        composer.text("");
                    } finally {
                        syncingComposer = false;
                    }
                }
                updateActionButtonStates();
            }
        });
    }

    private void requestNewChat() {
        AiController ctrl = controller();
        if (ctrl.turns().isEmpty()) {
            ctrl.reset();
            return;
        }
        saveDraft();
        minecraft.gui.setScreen(new ConfirmScreen(
            confirmed -> {
                minecraft.gui.setScreen(this);
                if (confirmed) {
                    followTail = true;
                    ctrl.reset();
                }
            },
            Component.translatable("rai.new"),
            Component.translatable("rai.new.confirm")
        ));
    }

    private void scrollToTail() {
        if (transcriptScroll != null) {
            transcriptScroll.setScrollY(transcriptScroll.maxScrollY());
        }
    }

    private void saveDraft() {
        if (composer != null) {
            controller().draft(composer.text());
        }
    }

    private static Box hairline() {
        return Ui.box()
            .widthPercent(1f)
            .height(1f)
            .shrink(0f)
            .background(t -> t.semantics().divider());
    }

    private static int aiAccentPrimary(io.github.richasy.rodel.ui.core.theme.UiTheme theme) {
        if (theme.isHighContrast()) {
            return theme.primary();
        }
        return theme.isLight() ? 0xFF5B4CE0 : 0xFF8B7CF6;
    }

    private static int aiAccentSecondary(io.github.richasy.rodel.ui.core.theme.UiTheme theme) {
        if (theme.isHighContrast()) {
            return theme.focus();
        }
        return theme.isLight() ? 0xFF0284C7 : 0xFF38BDF8;
    }

    private static Box noticeBanner(IconId icon, String message, boolean critical) {
        return Ui.row()
            .widthPercent(1f)
            .shrink(0f)
            .padding(12f, 10f, 12f, 10f)
            .gap(10f)
            .alignItems(FlexAlign.START)
            .background(t -> {
                int accent = critical ? t.semantics().critical() : t.semantics().warning();
                return t.isHighContrast() ? t.surface() : ColorUtil.withAlpha(accent, t.isLight() ? 0.11f : 0.16f);
            })
            .border(1f, t -> {
                int accent = critical ? t.semantics().critical() : t.semantics().warning();
                return t.isHighContrast() ? accent : ColorUtil.withAlpha(accent, 0.55f);
            })
            .children(
                Ui.icon(icon)
                    .iconSize(15f)
                    .color(t -> critical ? t.semantics().critical() : t.semantics().warning()),
                Ui.paragraph(message)
                    .fontSize(12.5f)
                    .grow(1f)
                    .minWidth(0f)
            );
    }

    @Override
    public void extractBackground(GuiGraphicsExtractor graphics, int mouseX, int mouseY, float partialTick) {
        if (RodelScreenHost.isHighContrast(minecraft)) {
            graphics.fill(0, 0, width, height, RodelThemes.HIGH_CONTRAST.surface());
            return;
        }
        if (minecraft != null && minecraft.level != null) {
            return;
        }
        super.extractBackground(graphics, mouseX, mouseY, partialTick);
    }

    @Override
    public void extractRenderState(GuiGraphicsExtractor graphics, int mouseX, int mouseY, float tick) {
        syncFromController();
        host.render(
            minecraft,
            font,
            graphics,
            width,
            height,
            mouseX,
            mouseY,
            RodelUiConfig.get().preferredThemeMode(),
            () -> "RodelAI · Turns: " + controller().turns().size(),
            (w, h) -> {
                Box rebuilt = compose(w, h);
                lastRevision = Integer.MIN_VALUE;
                return rebuilt;
            }
        );
        if (followTail && transcriptScroll != null) {
            float max = transcriptScroll.maxScrollY();
            if (max > 0f && Math.abs(transcriptScroll.scrollY() - max) > 1f) {
                transcriptScroll.setScrollY(max);
            }
        }
    }

    @Override
    public void clearFocus() {
        host.clearFocus();
        super.clearFocus();
    }

    @Override
    public void removed() {
        saveDraft();
        host.onRemoved(minecraft);
        super.removed();
    }

    @Override
    public void onClose() {
        saveDraft();
        minecraft.gui.setScreen(parentScreen());
    }

    @Override
    public boolean mouseClicked(MouseButtonEvent event, boolean doubleClick) {
        return host.mouseClicked(event);
    }

    @Override
    public boolean mouseReleased(MouseButtonEvent event) {
        return host.mouseReleased(event);
    }

    @Override
    public boolean mouseDragged(MouseButtonEvent event, double dx, double dy) {
        boolean handled = host.mouseDragged(event);
        if (transcriptScroll != null) {
            followTail = transcriptScroll.scrollY() >= transcriptScroll.maxScrollY() - 8f;
        }
        return handled;
    }

    @Override
    public boolean mouseScrolled(double x, double y, double horizontal, double vertical) {
        boolean handled = host.mouseScrolled(x, y, horizontal, vertical);
        if (transcriptScroll != null && vertical > 0) {
            followTail = false;
        } else if (transcriptScroll != null) {
            followTail = transcriptScroll.targetScrollY() >= transcriptScroll.maxScrollY() - 8f;
        }
        return handled;
    }

    @Override
    public boolean keyPressed(KeyEvent event) {
        if (event.isEscape() && !host.isComposingText()) {
            onClose();
            return true;
        }
        if (composer != null
            && host.uiRoot().focusedNode() == composer
            && !host.isComposingText()
            && !event.hasShiftDown()
            && (event.key() == InputConstants.KEY_RETURN || event.key() == InputConstants.KEY_NUMPADENTER)
        ) {
            submitMessage();
            return true;
        }
        return host.keyPressed(event);
    }

    @Override
    public boolean keyReleased(KeyEvent event) {
        return host.keyReleased(event);
    }

    @Override
    public boolean charTyped(CharacterEvent event) {
        return host.charTyped(event);
    }

    @Override
    public boolean preeditUpdated(PreeditEvent event) {
        return host.preeditUpdated(event);
    }

    @Override
    public boolean capturesInput() {
        return host.capturesTextInput();
    }

    @Override
    public boolean isInputCaptured() {
        return host.capturesTextInput();
    }
}
