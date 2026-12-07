package dev.richasy.worldreroll.rodelui;

import dev.richasy.worldreroll.VillageProgressScreen;
import io.github.richasy.rodel.ui.core.input.KeyCode;
import io.github.richasy.rodel.ui.core.layout.FlexAlign;
import io.github.richasy.rodel.ui.core.layout.Justify;
import io.github.richasy.rodel.ui.core.scene.FontRole;
import io.github.richasy.rodel.ui.core.scene.IconId;
import io.github.richasy.rodel.ui.core.widget.Box;
import io.github.richasy.rodel.ui.core.widget.SurfacePanel;
import io.github.richasy.rodel.ui.core.widget.Ui;
import io.github.richasy.rodel.ui.mc.api.RodelScreenHost;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.input.CharacterEvent;
import net.minecraft.client.input.KeyEvent;
import net.minecraft.client.input.MouseButtonEvent;
import net.minecraft.client.input.PreeditEvent;
import net.minecraft.network.chat.Component;

/** Non-pausing frosted Rodel UI progress overlay for World Reroll village spawn preparation. */
public final class RodelVillageProgressScreen extends VillageProgressScreen {
    private final RodelScreenHost host = new RodelScreenHost();

    public RodelVillageProgressScreen(Component message, Runnable cancel) {
        super(message, cancel);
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

    private Box compose(float logicalWidth, float logicalHeight) {
        boolean compact = logicalWidth < 640f;
        float panelW = compact
            ? Math.max(300f, logicalWidth - 32f)
            : Math.min(460f, Math.max(320f, logicalWidth - 48f));

        Box content = Ui.column()
            .widthPercent(1f)
            .shrink(0f)
            .padding(20f, 18f, 20f, 18f)
            .gap(14f)
            .children(
                Ui.row()
                    .widthPercent(1f)
                    .gap(12f)
                    .alignItems(FlexAlign.CENTER)
                    .children(
                        RodelWorldRerollSupport.framedIcon(IconId.LOCATE, RodelWorldRerollSupport::explorationAccentPrimary),
                        Ui.paragraph(getTitle().getString())
                            .fontRole(FontRole.UI_SEMIBOLD)
                            .fontSize(14.5f)
                            .grow(1f)
                            .minWidth(0f)
                    ),
                Ui.indeterminateProgressBar()
                    .id("wr-progress-bar")
                    .widthPercent(1f)
                    .height(6f),
                Ui.row()
                    .widthPercent(1f)
                    .justifyContent(Justify.END)
                    .children(
                        Ui.button(Component.translatable("gui.cancel").getString())
                            .id("wr-progress-cancel")
                            .minWidth(120f)
                            .height(36f)
                            .fontSize(13.5f)
                            .onClick(cancelAction())
                    )
            );

        SurfacePanel panel = RodelWorldRerollSupport.ornamentedPanel(
            "wr-progress-panel",
            panelW,
            RodelWorldRerollSupport::explorationAccentPrimary,
            RodelWorldRerollSupport::explorationAccentSecondary,
            0.68f,
            0.64f
        )
            .children(
                content
            );

        return Ui.column()
            .fillSize()
            .alignItems(FlexAlign.CENTER)
            .justifyContent(Justify.CENTER)
            .padding(compact ? 16f : 24f)
            .children(panel);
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
            () -> "WorldReroll · VillageProgress",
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
