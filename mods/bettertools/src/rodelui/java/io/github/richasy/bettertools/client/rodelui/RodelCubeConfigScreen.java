package io.github.richasy.bettertools.client.rodelui;

import io.github.richasy.bettertools.client.CubeClientConfig;
import io.github.richasy.rodel.ui.core.input.KeyCode;
import io.github.richasy.rodel.ui.core.layout.FlexAlign;
import io.github.richasy.rodel.ui.core.layout.Justify;
import io.github.richasy.rodel.ui.core.scene.FontRole;
import io.github.richasy.rodel.ui.core.scene.IconId;
import io.github.richasy.rodel.ui.core.theme.ColorUtil;
import io.github.richasy.rodel.ui.core.theme.RodelThemes;
import io.github.richasy.rodel.ui.core.widget.Box;
import io.github.richasy.rodel.ui.core.widget.EditorialButton.Variant;
import io.github.richasy.rodel.ui.core.widget.InfoBar;
import io.github.richasy.rodel.ui.core.widget.SegmentedControl;
import io.github.richasy.rodel.ui.core.widget.SurfacePanel;
import io.github.richasy.rodel.ui.core.widget.Ui;
import io.github.richasy.rodel.ui.mc.api.RodelScreenHost;
import io.github.richasy.rodel.ui.mc.config.RodelUiConfig;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.gui.screens.Screen;
import net.minecraft.client.input.CharacterEvent;
import net.minecraft.client.input.KeyEvent;
import net.minecraft.client.input.MouseButtonEvent;
import net.minecraft.client.input.PreeditEvent;
import net.minecraft.network.chat.Component;

import java.util.List;

/** Frosted Rodel UI settings screen for BetterTools' standalone fallback palette. */
public final class RodelCubeConfigScreen extends CubeClientConfig {
    private final RodelScreenHost host = new RodelScreenHost();
    private boolean draftDark = dark();
    private Component error;

    public RodelCubeConfigScreen(Screen parent) {
        super(parent);
    }

    @Override
    protected void init() {
        host.bindMinecraft(minecraft);
        float w = Math.max(1f, width / RodelScreenHost.DESIGN_SCALE);
        float h = Math.max(1f, height / RodelScreenHost.DESIGN_SCALE);
        host.attachTree(compose(w, h), host.resolveTheme(minecraft, RodelUiConfig.get().preferredThemeMode()), w, h);
        host.uiRoot().shortcuts().clear();
        host.uiRoot().shortcuts().register(KeyCode.ESCAPE, 0, this::onClose);
    }

    private void rebuild() {
        float w = Math.max(1f, width / RodelScreenHost.DESIGN_SCALE);
        float h = Math.max(1f, height / RodelScreenHost.DESIGN_SCALE);
        host.setTree(compose(w, h));
    }

    private void commit() {
        Component failure = persistDarkTheme(draftDark);
        if (failure == null) {
            onClose();
        } else {
            error = failure;
            rebuild();
        }
    }

    private Box compose(float logicalWidth, float logicalHeight) {
        boolean compact = logicalWidth < 640f;
        float panelW = compact
            ? Math.max(300f, logicalWidth - 32f)
            : Math.min(480f, Math.max(340f, logicalWidth - 48f));

        String lightText = Component.translatable("bettertools.config.light").getString();
        String darkText = Component.translatable("bettertools.config.dark").getString();
        SegmentedControl<Boolean> themeControl = Ui.segmented(
            List.of(
                SegmentedControl.Item.of(Boolean.FALSE, lightText),
                SegmentedControl.Item.of(Boolean.TRUE, darkText)
            ),
            draftDark
        )
            .id("bt-config-theme-segmented")
            .onChange(value -> {
                draftDark = Boolean.TRUE.equals(value);
                rebuild();
            });

        Box iconBadge = Ui.box()
            .size(34f, 34f)
            .shrink(0f)
            .alignItems(FlexAlign.CENTER)
            .justifyContent(Justify.CENTER)
            .background(t -> t.isHighContrast() ? t.surface() : ColorUtil.withAlpha(t.primary(), t.isLight() ? 0.12f : 0.18f))
            .border(1f, t -> t.isHighContrast() ? t.primary() : ColorUtil.withAlpha(t.primary(), 0.45f))
            .children(Ui.icon(IconId.TOOLBOX).iconSize(17f).color(t -> t.primary()));

        Box header = Ui.row()
            .widthPercent(1f)
            .minHeight(58f)
            .shrink(0f)
            .padding(20f, 12f, 20f, 12f)
            .gap(12f)
            .alignItems(FlexAlign.CENTER)
            .children(
                iconBadge,
                Ui.label(getTitle().getString())
                    .fontRole(FontRole.UI_BOLD)
                    .fontSize(17f)
                    .grow(1f)
                    .minWidth(0f)
            );

        Box body = Ui.column()
            .widthPercent(1f)
            .shrink(0f)
            .padding(20f, 16f, 20f, 16f)
            .gap(12f)
            .children(
                Ui.settingRow(
                    Component.translatable(
                        "bettertools.config.theme",
                        Component.translatable(draftDark ? "bettertools.config.dark" : "bettertools.config.light")
                    ).getString()
                )
                    .control(themeControl)
                    .widthPercent(1f)
            );

        if (error != null) {
            body.add(Ui.infoBar(InfoBar.Tone.CRITICAL, error.getString(), null).widthPercent(1f));
        }

        Box footer = Ui.row()
            .id("bt-config-footer")
            .widthPercent(1f)
            .shrink(0f)
            .padding(20f, 14f, 20f, 14f)
            .gap(10f)
            .alignItems(FlexAlign.CENTER)
            .children(
                Ui.editorialButton(Component.translatable("gui.done").getString())
                    .id("bt-config-done")
                    .variant(Variant.PRIMARY_SOLID)
                    .grow(1f)
                    .minWidth(0f)
                    .height(38f)
                    .fontSize(13.5f)
                    .onClick(this::commit),
                Ui.button(Component.translatable("gui.cancel").getString())
                    .id("bt-config-cancel")
                    .grow(1f)
                    .minWidth(0f)
                    .height(38f)
                    .fontSize(13.5f)
                    .onClick(this::onClose)
            );

        SurfacePanel panel = Ui.panel()
            .id("bt-config-panel")
            .acrylic(true)
            .elevatedShadow(true)
            .column()
            .width(panelW)
            .children(
                Ui.box().widthPercent(1f).height(2f).shrink(0f).background(t -> t.primary()),
                header,
                Ui.box().widthPercent(1f).height(1f).shrink(0f).background(t -> t.semantics().divider()),
                body,
                Ui.box().widthPercent(1f).height(1f).shrink(0f).background(t -> t.semantics().divider()),
                footer
            );

        return Ui.column()
            .fillSize()
            .alignItems(FlexAlign.CENTER)
            .justifyContent(Justify.CENTER)
            .padding(compact ? 16f : 24f)
            .background(t -> t.isHighContrast()
                ? t.surface()
                : ColorUtil.withAlpha(t.semantics().overlayScrim(), t.isLight() ? 0.36f : 0.48f))
            .children(panel);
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
        host.render(
            minecraft,
            font,
            graphics,
            width,
            height,
            mouseX,
            mouseY,
            RodelUiConfig.get().preferredThemeMode(),
            () -> "BetterTools · Config",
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
