package dev.richasy.worldreroll.rodelui;

import dev.richasy.worldreroll.RerollFailureScreen;
import io.github.richasy.rodel.ui.core.input.KeyCode;
import io.github.richasy.rodel.ui.core.layout.FlexAlign;
import io.github.richasy.rodel.ui.core.scene.IconId;
import io.github.richasy.rodel.ui.core.theme.UiTheme;
import io.github.richasy.rodel.ui.core.widget.Box;
import io.github.richasy.rodel.ui.core.widget.EditorialButton.Variant;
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

import java.util.function.Function;

/** Frosted Rodel UI failure-retry dialog preserving RerollFailureScreen's exact retry/back/abandon lifecycle. */
public final class RodelRerollFailureScreen extends RerollFailureScreen {
    private final RodelScreenHost host = new RodelScreenHost();

    public RodelRerollFailureScreen(Screen parent, Runnable retry, Runnable back, Runnable abandon) {
        super(parent, retry, back, abandon);
    }

    @Override
    protected void init() {
        host.bindMinecraft(minecraft);
        float w = Math.max(1f, width / RodelScreenHost.DESIGN_SCALE);
        float h = Math.max(1f, height / RodelScreenHost.DESIGN_SCALE);
        host.attachTree(compose(w, h), host.resolveTheme(minecraft, RodelWorldRerollSupport.preferredMode()), w, h);
        host.uiRoot().shortcuts().clear();
        host.uiRoot().shortcuts().register(KeyCode.ESCAPE, 0, this::onClose);
        host.uiRoot().shortcuts().register(KeyCode.ENTER, 0, acceptAction());
        host.uiRoot().shortcuts().register(KeyCode.KP_ENTER, 0, acceptAction());
    }

    private Box compose(float logicalWidth, float logicalHeight) {
        boolean compact = logicalWidth < 640f || logicalHeight < 480f;
        float panelW = compact
            ? Math.max(300f, logicalWidth - 32f)
            : Math.min(500f, Math.max(340f, logicalWidth - 48f));
        float maxBodyH = Math.max(120f, logicalHeight - 200f);

        Function<UiTheme, Integer> accent = t -> t.semantics().critical();

        Box bodyContent = Ui.column()
            .widthPercent(1f)
            .shrink(0f)
            .padding(20f, 16f, 20f, 16f)
            .children(
                Ui.paragraph(messageComponent().getString())
                    .fontSize(13.5f)
            );

        ScrollArea bodyScroll = Ui.scrollArea()
            .id("wr-failure-scroll")
            .widthPercent(1f)
            .maxHeight(maxBodyH)
            .shrink(1f)
            .children(bodyContent);

        Box footer = Ui.row()
            .id("wr-failure-footer")
            .widthPercent(1f)
            .shrink(0f)
            .padding(20f, 14f, 20f, 14f)
            .gap(10f)
            .alignItems(FlexAlign.CENTER)
            .children(
                Ui.editorialButton(Component.translatable(acceptTranslationKey()).getString())
                    .id("wr-failure-retry")
                    .variant(Variant.PRIMARY_SOLID)
                    .icon(IconId.REFRESH)
                    .grow(1f)
                    .minWidth(0f)
                    .height(38f)
                    .fontSize(13.5f)
                    .onClick(acceptAction()),
                Ui.button(Component.translatable(cancelTranslationKey()).getString())
                    .id("wr-failure-back")
                    .grow(1f)
                    .minWidth(0f)
                    .height(38f)
                    .fontSize(13.5f)
                    .onClick(this::onClose)
            );

        SurfacePanel panel = Ui.panel()
            .id("wr-failure-panel")
            .acrylic(true)
            .elevatedShadow(true)
            .column()
            .width(panelW)
            .children(
                RodelWorldRerollSupport.crownBar(accent),
                RodelWorldRerollSupport.headerRow(IconId.ERROR, getTitle().getString(), accent, null),
                RodelWorldRerollSupport.hairline(),
                bodyScroll,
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
            () -> "WorldReroll · Failure",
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
