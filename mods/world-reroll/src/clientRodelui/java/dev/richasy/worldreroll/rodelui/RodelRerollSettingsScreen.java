package dev.richasy.worldreroll.rodelui;

import dev.richasy.worldreroll.RerollSettingsScreen;
import io.github.richasy.rodel.ui.core.input.CursorShape;
import io.github.richasy.rodel.ui.core.input.KeyCode;
import io.github.richasy.rodel.ui.core.input.UiContext;
import io.github.richasy.rodel.ui.core.layout.FlexAlign;
import io.github.richasy.rodel.ui.core.layout.Justify;
import io.github.richasy.rodel.ui.core.layout.UiNode;
import io.github.richasy.rodel.ui.core.scene.BevelStyle;
import io.github.richasy.rodel.ui.core.scene.FontRole;
import io.github.richasy.rodel.ui.core.scene.IconId;
import io.github.richasy.rodel.ui.core.scene.SceneCanvas;
import io.github.richasy.rodel.ui.core.theme.ColorUtil;
import io.github.richasy.rodel.ui.core.theme.UiTheme;
import io.github.richasy.rodel.ui.core.widget.Box;
import io.github.richasy.rodel.ui.core.widget.EditorialButton.Variant;
import io.github.richasy.rodel.ui.core.widget.InfoBar;
import io.github.richasy.rodel.ui.core.widget.ScrollArea;
import io.github.richasy.rodel.ui.core.widget.SurfacePanel;
import io.github.richasy.rodel.ui.core.widget.Ui;
import io.github.richasy.rodel.ui.mc.api.RodelScreenHost;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.gui.screens.Screen;
import net.minecraft.client.input.CharacterEvent;
import net.minecraft.client.input.KeyEvent;
import net.minecraft.client.input.MouseButtonEvent;
import net.minecraft.client.input.PreeditEvent;
import net.minecraft.network.chat.Component;

/** Frosted Rodel UI presentation for World Reroll spawn preference selection. */
public final class RodelRerollSettingsScreen extends RerollSettingsScreen {
    private final RodelScreenHost host = new RodelScreenHost();

    public RodelRerollSettingsScreen(Screen parent) {
        super(parent);
    }

    @Override
    protected void init() {
        host.bindMinecraft(minecraft);
        float w = Math.max(1f, width / RodelScreenHost.DESIGN_SCALE);
        float h = Math.max(1f, height / RodelScreenHost.DESIGN_SCALE);
        Box tree = compose(w, h);
        host.attachTree(tree, host.resolveTheme(minecraft, RodelWorldRerollSupport.preferredMode()), w, h);
        registerShortcuts();
    }

    private void registerShortcuts() {
        host.uiRoot().shortcuts().clear();
        host.uiRoot().shortcuts().register(KeyCode.ESCAPE, 0, this::onClose);
        host.uiRoot().shortcuts().register(KeyCode.ENTER, 0, this::openConfirm);
        host.uiRoot().shortcuts().register(KeyCode.KP_ENTER, 0, this::openConfirm);
    }

    private void rebuild() {
        float w = Math.max(1f, width / RodelScreenHost.DESIGN_SCALE);
        float h = Math.max(1f, height / RodelScreenHost.DESIGN_SCALE);
        host.setTree(compose(w, h));
    }

    private Box compose(float logicalWidth, float logicalHeight) {
        boolean compact = logicalWidth < 680f || logicalHeight < 520f;
        float panelW = compact
            ? Math.max(320f, logicalWidth - 32f)
            : Math.min(540f, Math.max(360f, logicalWidth - 48f));
        float maxBodyH = Math.max(160f, logicalHeight - 210f);

        Box settingsAction = Ui.row()
            .shrink(0f)
            .children(
                Ui.iconButton(IconId.SETTINGS, Component.translatable("worldreroll.config.title").getString())
                    .id("wr-open-config")
                    .subtle()
                    .size(34f, 34f)
                    .iconSize(16f)
                    .onClick(this::openConfig)
            );

        Box bodyContent = Ui.column()
            .widthPercent(1f)
            .shrink(0f)
            .padding(20f, 16f, 20f, 16f)
            .gap(12f)
            .children(
                Ui.paragraph(Component.translatable("worldreroll.settings.description").getString())
                    .fontSize(13.5f)
                    .muted(),
                choiceCard(
                    "wr-choice-random",
                    IconId.COMPASS,
                    Component.translatable("worldreroll.settings.random").getString(),
                    Component.translatable("worldreroll.settings.random_hint").getString(),
                    !isVillageSelected(),
                    true,
                    () -> {
                        selectVillage(false);
                        rebuild();
                    }
                ),
                choiceCard(
                    "wr-choice-village",
                    IconId.LOCATE,
                    Component.translatable("worldreroll.settings.village").getString(),
                    Component.translatable(
                        hasStructures() ? "worldreroll.settings.village_hint" : "worldreroll.settings.structures_off"
                    ).getString(),
                    isVillageSelected(),
                    hasStructures(),
                    () -> {
                        if (hasStructures()) {
                            selectVillage(true);
                            rebuild();
                        }
                    }
                ),
                Ui.row()
                    .widthPercent(1f)
                    .shrink(0f)
                    .padding(12f, 10f, 12f, 10f)
                    .gap(10f)
                    .alignItems(FlexAlign.CENTER)
                    .background(t -> t.isHighContrast()
                        ? t.surface()
                        : ColorUtil.withAlpha(t.semantics().info(), t.isLight() ? 0.10f : 0.15f))
                    .border(1f, t -> t.isHighContrast()
                        ? t.semantics().info()
                        : ColorUtil.withAlpha(t.semantics().info(), 0.45f))
                    .children(
                        Ui.icon(IconId.INFO).iconSize(15f).color(t -> t.semantics().info()),
                        Ui.paragraph(Component.translatable("worldreroll.settings.warning").getString())
                            .fontSize(12f)
                            .grow(1f)
                            .minWidth(0f)
                    )
            );

        ScrollArea bodyScroll = Ui.scrollArea()
            .id("wr-settings-scroll")
            .widthPercent(1f)
            .maxHeight(maxBodyH)
            .shrink(1f)
            .children(bodyContent);

        Box footer = Ui.row()
            .id("wr-settings-footer")
            .widthPercent(1f)
            .shrink(0f)
            .padding(20f, 14f, 20f, 14f)
            .gap(10f)
            .alignItems(FlexAlign.CENTER)
            .children(
                Ui.editorialButton(Component.translatable("worldreroll.settings.continue").getString())
                    .id("wr-continue")
                    .variant(Variant.PRIMARY_SOLID)
                    .icon(IconId.ARROW_RIGHT)
                    .grow(1f)
                    .minWidth(0f)
                    .height(38f)
                    .fontSize(13.5f)
                    .onClick(this::openConfirm),
                Ui.button(Component.translatable("gui.cancel").getString())
                    .id("wr-cancel")
                    .grow(1f)
                    .minWidth(0f)
                    .height(38f)
                    .fontSize(13.5f)
                    .onClick(this::onClose)
            );

        SurfacePanel panel = Ui.panel()
            .id("wr-settings-panel")
            .acrylic(true)
            .elevatedShadow(true)
            .column()
            .width(panelW)
            .children(
                RodelWorldRerollSupport.crownBar(t -> t.primary()),
                RodelWorldRerollSupport.headerRow(
                    IconId.REFRESH,
                    getTitle().getString(),
                    t -> t.primary(),
                    settingsAction
                ),
                RodelWorldRerollSupport.hairline(),
                bodyScroll,
                RodelWorldRerollSupport.hairline(),
                footer
            );

        return RodelWorldRerollSupport.modalBackdropStage(panel, compact);
    }

    private ChoiceCardNode choiceCard(
        String id,
        IconId icon,
        String label,
        String hint,
        boolean selected,
        boolean enabled,
        Runnable onSelect
    ) {
        Box indicator = Ui.box()
            .size(18f, 18f)
            .shrink(0f)
            .alignItems(FlexAlign.CENTER)
            .justifyContent(Justify.CENTER)
            .background(t -> selected ? t.primary() : 0)
            .border(1.5f, t -> !enabled ? t.muted() : (selected ? t.primary() : t.edge()));
        if (selected) {
            indicator.add(Ui.icon(IconId.CHECK).iconSize(11f).color(t -> t.primaryInk()));
        }

        Box textCol = Ui.column()
            .grow(1f)
            .minWidth(0f)
            .gap(3f)
            .children(
                Ui.label(label)
                    .fontRole(FontRole.UI_SEMIBOLD)
                    .fontSize(14f)
                    .color(t -> enabled ? t.ink() : t.muted())
                    .widthPercent(1f),
                Ui.paragraph(hint)
                    .fontSize(12f)
                    .color(t -> enabled ? t.muted() : t.quiet())
            );

        ChoiceCardNode card = new ChoiceCardNode(selected, enabled, onSelect)
            .id(id)
            .row()
            .widthPercent(1f)
            .shrink(0f)
            .padding(14f, 12f, 14f, 12f)
            .gap(12f)
            .alignItems(FlexAlign.CENTER)
            .children(
                Ui.icon(icon).iconSize(18f).color(t -> !enabled ? t.muted() : (selected ? t.primary() : t.muted())),
                textCol,
                indicator
            );
        return card;
    }

    private static final class ChoiceCardNode extends UiNode<ChoiceCardNode> {
        private final boolean selected;
        private final boolean enabled;
        private final Runnable onSelect;

        private ChoiceCardNode(boolean selected, boolean enabled, Runnable onSelect) {
            this.selected = selected;
            this.enabled = enabled;
            this.onSelect = onSelect;
        }

        @Override
        public boolean isInteractive() {
            return enabled;
        }

        @Override
        public boolean isFocusable() {
            return enabled;
        }

        @Override
        public CursorShape preferredCursor() {
            return enabled ? CursorShape.POINTER : CursorShape.NOT_ALLOWED;
        }

        @Override
        public boolean onPointerDown(float x, float y, int button) {
            return enabled && button == 0;
        }

        @Override
        public boolean onPointerUp(float x, float y, int button, boolean inside) {
            if (enabled && button == 0 && inside) {
                onSelect.run();
                return true;
            }
            return false;
        }

        @Override
        public boolean onKeyDown(int keyCode, int modifiers) {
            if (enabled && (keyCode == KeyCode.SPACE || keyCode == KeyCode.ENTER || keyCode == KeyCode.KP_ENTER)) {
                onSelect.run();
                return true;
            }
            return false;
        }

        @Override
        protected void render(SceneCanvas canvas, UiContext ctx) {
            UiTheme t = ctx.theme();
            int fill;
            if (!enabled) {
                fill = ColorUtil.withAlpha(t.surfaceDisabled(), 0.55f);
            } else if (selected) {
                fill = t.isHighContrast() ? t.selectionSurface() : ColorUtil.withAlpha(t.primary(), t.isLight() ? 0.14f : 0.20f);
            } else if (isHovered()) {
                fill = ColorUtil.withAlpha(t.surfaceHover(), t.isLight() ? 0.72f : 0.60f);
            } else {
                fill = ColorUtil.withAlpha(t.surfaceTopSheen(), t.isLight() ? 0.48f : 0.34f);
            }
            int border = !enabled ? t.edge() : (selected ? t.primary() : (isHovered() ? t.buttonEdge() : t.edge()));
            canvas.surface(bounds(), t.cornerRadius(), fill, fill, selected ? 1.5f : 1f, border, BevelStyle.FLAT, 0, 0, 0);
            if (isFocused() && ctx.focusVisible()) {
                canvas.focusRing(bounds(), t.focus(), 2f, 2f);
            }
        }
    }

    @Override
    public void extractBackground(GuiGraphicsExtractor graphics, int mouseX, int mouseY, float partialTick) {
        if (!RodelWorldRerollSupport.renderTransparentInGameBackground(minecraft, graphics, width, height)) {
            super.extractBackground(graphics, mouseX, mouseY, partialTick);
        }
    }

    @Override
    public void extractRenderState(GuiGraphicsExtractor graphics, int mouseX, int mouseY, float delta) {
        host.render(
            minecraft,
            font,
            graphics,
            width,
            height,
            mouseX,
            mouseY,
            RodelWorldRerollSupport.preferredMode(),
            () -> "WorldReroll · Settings",
            this::compose
        );
    }

    @Override
    public void clearFocus() {
        host.clearFocus();
        super.clearFocus();
    }

    @Override
    public void removed() {
        host.onRemoved(minecraft);
        super.removed();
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
        return host.mouseDragged(event);
    }

    @Override
    public boolean mouseScrolled(double x, double y, double horizontal, double vertical) {
        return host.mouseScrolled(x, y, horizontal, vertical);
    }

    @Override
    public boolean keyPressed(KeyEvent event) {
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
