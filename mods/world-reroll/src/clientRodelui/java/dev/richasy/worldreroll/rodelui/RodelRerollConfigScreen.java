package dev.richasy.worldreroll.rodelui;

import dev.richasy.worldreroll.RerollClientConfig;
import io.github.richasy.rodel.ui.core.input.KeyCode;
import io.github.richasy.rodel.ui.core.layout.FlexAlign;
import io.github.richasy.rodel.ui.core.scene.IconId;
import io.github.richasy.rodel.ui.core.widget.Box;
import io.github.richasy.rodel.ui.core.widget.EditorialButton.Variant;
import io.github.richasy.rodel.ui.core.widget.InfoBar;
import io.github.richasy.rodel.ui.core.widget.SegmentedControl;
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

import java.util.List;

/** Frosted Rodel UI configuration screen for World Reroll's standalone fallback palette. */
public final class RodelRerollConfigScreen extends RerollClientConfig {
    private final RodelScreenHost host = new RodelScreenHost();
    private boolean draftDark = dark();
    private Component error;

    public RodelRerollConfigScreen(Screen parent) {
        super(parent);
    }

    @Override
    protected void init() {
        host.bindMinecraft(minecraft);
        float w = Math.max(1f, width / RodelScreenHost.DESIGN_SCALE);
        float h = Math.max(1f, height / RodelScreenHost.DESIGN_SCALE);
        host.attachTree(compose(w, h), host.resolveTheme(minecraft, RodelWorldRerollSupport.preferredMode()), w, h);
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

        String lightText = Component.translatable("worldreroll.config.light").getString();
        String darkText = Component.translatable("worldreroll.config.dark").getString();
        SegmentedControl<Boolean> themeControl = Ui.segmented(
            List.of(
                SegmentedControl.Item.of(Boolean.FALSE, lightText),
                SegmentedControl.Item.of(Boolean.TRUE, darkText)
            ),
            draftDark
        )
            .id("wr-config-theme-segmented")
            .onChange(value -> {
                draftDark = Boolean.TRUE.equals(value);
                rebuild();
            });

        Box body = Ui.column()
            .widthPercent(1f)
            .shrink(0f)
            .padding(20f, 16f, 20f, 16f)
            .gap(12f)
            .children(
                Ui.settingRow(
                    Component.translatable(
                        "worldreroll.config.theme",
                        Component.translatable(draftDark ? "worldreroll.config.dark" : "worldreroll.config.light")
                    ).getString()
                )
                    .control(themeControl)
                    .widthPercent(1f)
            );

        if (error != null) {
            body.add(Ui.infoBar(InfoBar.Tone.CRITICAL, error.getString(), null).widthPercent(1f));
        }

        Box footer = Ui.row()
            .id("wr-config-footer")
            .widthPercent(1f)
            .shrink(0f)
            .padding(20f, 14f, 20f, 14f)
            .gap(10f)
            .alignItems(FlexAlign.CENTER)
            .children(
                Ui.editorialButton(Component.translatable("gui.done").getString())
                    .id("wr-config-done")
                    .variant(Variant.PRIMARY_SOLID)
                    .grow(1f)
                    .minWidth(0f)
                    .height(38f)
                    .fontSize(13.5f)
                    .onClick(this::commit),
                Ui.button(Component.translatable("gui.cancel").getString())
                    .id("wr-config-cancel")
                    .grow(1f)
                    .minWidth(0f)
                    .height(38f)
                    .fontSize(13.5f)
                    .onClick(this::onClose)
            );

        SurfacePanel panel = Ui.panel()
            .id("wr-config-panel")
            .acrylic(true)
            .elevatedShadow(true)
            .column()
            .width(panelW)
            .children(
                RodelWorldRerollSupport.crownBar(t -> t.primary()),
                RodelWorldRerollSupport.headerRow(IconId.SETTINGS, getTitle().getString(), t -> t.primary(), null),
                RodelWorldRerollSupport.hairline(),
                body,
                RodelWorldRerollSupport.hairline(),
                footer
            );

        return RodelWorldRerollSupport.modalBackdropStage(panel, compact);
    }

    @Override
    public void extractBackground(GuiGraphicsExtractor graphics, int mouseX, int mouseY, float partialTick) {
        if (!RodelWorldRerollSupport.renderTransparentInGameBackground(minecraft, graphics, width, height)) {
            super.extractBackground(graphics, mouseX, mouseY, partialTick);
        }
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
            RodelWorldRerollSupport.preferredMode(),
            () -> "WorldReroll · Config",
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
