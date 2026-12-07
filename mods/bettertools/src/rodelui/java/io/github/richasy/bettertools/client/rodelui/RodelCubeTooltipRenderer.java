package io.github.richasy.bettertools.client.rodelui;

import io.github.richasy.bettertools.CubeState;
import io.github.richasy.bettertools.CubeTooltip;
import io.github.richasy.bettertools.ToolKind;
import io.github.richasy.bettertools.client.ToolOutlineTexture;
import io.github.richasy.rodel.ui.core.scene.BevelStyle;
import io.github.richasy.rodel.ui.core.scene.DrawCommand;
import io.github.richasy.rodel.ui.core.scene.FontRole;
import io.github.richasy.rodel.ui.core.scene.IconId;
import io.github.richasy.rodel.ui.core.scene.Rect;
import io.github.richasy.rodel.ui.core.scene.SurfaceOrnamentPayload;
import io.github.richasy.rodel.ui.core.theme.ColorUtil;
import io.github.richasy.rodel.ui.core.theme.InGamePalette;
import io.github.richasy.rodel.ui.core.theme.RodelThemes;
import io.github.richasy.rodel.ui.core.theme.UiTheme;
import io.github.richasy.rodel.ui.mc.api.RodelScreenHost;
import io.github.richasy.rodel.ui.mc.api.RodelUiExtensions;
import io.github.richasy.rodel.ui.mc.font.RodelFontEngine;
import io.github.richasy.rodel.ui.mc.render.RodelIcons;
import io.github.richasy.rodel.ui.mc.render.RodelOrnamentRenderer;
import io.github.richasy.rodel.ui.mc.render.ShadowSdfRenderState;
import io.github.richasy.rodel.ui.mc.render.SurfaceSdfRenderState;
import net.minecraft.client.Minecraft;
import net.minecraft.client.gui.Font;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.gui.navigation.ScreenRectangle;
import net.minecraft.client.renderer.RenderPipelines;
import net.minecraft.core.NonNullList;
import net.minecraft.network.chat.Component;
import net.minecraft.world.item.ItemStack;

import java.util.ArrayList;
import java.util.List;

/**
 * Architectural 0px SDF + FreeType MiSans + Fluent Icons renderer for BetterTools' Tool Cube
 * tooltip when {@code rodel_ui_runtime} is loaded.
 */
public final class RodelCubeTooltipRenderer {
    private static final float DESIGN_SCALE = RodelScreenHost.DESIGN_SCALE;
    private static final int CELL = 24;
    private static final int STEP = 26;
    private static final int HEADER = 22;
    private static final int FOOTER = 20;
    private static final int GRID_HEIGHT = STEP + CELL;
    private static final float TITLE_SIZE = 15.5f;
    private static final float ROW_TITLE_SIZE = 14.0f;
    private static final float SUB_SIZE = 12.0f;
    private static final float DETAIL_TITLE_SIZE = 14.5f;
    private static final float DETAIL_BODY_SIZE = 12.5f;
    private static final int DETAIL_LINE_H = 10;

    private RodelCubeTooltipRenderer() {}

    public static int getWidth(CubeTooltip preview, NonNullList<ItemStack> items, Font font) {
        String title = preview.title().getString();
        int titleW = measureGuiWidth(title, FontRole.UI_BOLD, TITLE_SIZE, font);
        int labelW = labelWidth(font);
        int controlsW = controlsWidth(items, font);
        return Math.max(204, Math.max(titleW + 52,
            Math.max(labelW + 10 + CubeState.COLUMNS * STEP - 2 + 14, controlsW + 16)));
    }

    public static int getHeight(CubeTooltip preview, NonNullList<ItemStack> items) {
        Font font = Minecraft.getInstance().font;
        return HEADER + GRID_HEIGHT + FOOTER + 10 + detailHeight(preview, items, font);
    }

    public static void render(
        CubeTooltip preview,
        NonNullList<ItemStack> items,
        Font font,
        int x,
        int y,
        GuiGraphicsExtractor graphics
    ) {
        UiTheme theme = RodelUiExtensions.resolveActiveTheme(Minecraft.getInstance());
        ScreenRectangle scissor = graphics.scissorStack.peek();
        int cardW = getWidth(preview, items, font);
        int dHeight = detailHeight(preview, items, font);
        int cardY = y + dHeight;
        int cardH = HEADER + GRID_HEIGHT + FOOTER + 10;
        int labelW = labelWidth(font);
        int gridX = x + 8 + labelW + 10;
        int gridY = cardY + HEADER + 3;

        // 1. Main card shadow + architectural surface + top primary accent bar
        Rect cardRect = new Rect(x, cardY, cardW, cardH);
        if (!theme.isHighContrast()) {
            emitShadow(graphics, cardRect, 8f, 0f, 3f, theme.shadow(), scissor);
        }
        int panelTop = theme.isHighContrast()
            ? theme.surface()
            : ColorUtil.withAlpha(theme.surfaceTopSheen(), theme.isLight() ? 0.96f : 0.94f);
        int panelBot = theme.isHighContrast()
            ? theme.surface()
            : ColorUtil.withAlpha(theme.surfaceBottomSheen(), theme.isLight() ? 0.98f : 0.96f);
        int panelEdge = theme.isHighContrast() ? theme.focus() : theme.edge();
        int accentPrimary = cubeAccentPrimary(theme);
        int accentSecondary = cubeAccentSecondary(theme);
        emitSurface(graphics, cardRect, panelTop, panelBot, theme.isHighContrast() ? 1.5f : 1.0f, panelEdge, scissor);
        if (!theme.isHighContrast()) {
            emitOrnamentLogical(
                graphics,
                x + 1,
                cardY + 1,
                cardW - 2,
                cardH - 2,
                SurfaceOrnamentPayload.of(
                    SurfaceOrnamentPayload.MOTIF_ISOMETRIC_CUBE,
                    SurfaceOrnamentPayload.ROLE_HERO,
                    accentPrimary,
                    accentSecondary,
                    theme,
                    0.66f,
                    0.60f
                ),
                scissor
            );
        }
        emitSurface(graphics, new Rect(x, cardY, cardW, 2f), accentPrimary, accentSecondary, 0f, 0, scissor);

        // Header horizontal divider rule
        String titleStr = preview.title().getString();
        int titleW = measureGuiWidth(titleStr, FontRole.UI_BOLD, TITLE_SIZE, font);
        int ruleStart = x + 26 + titleW;
        int ruleEnd = x + cardW - 22;
        if (ruleEnd > ruleStart + 4) {
            emitSurface(graphics, new Rect(ruleStart, cardY + 12f, ruleEnd - ruleStart, 1f),
                theme.semantics().divider(), theme.semantics().divider(), 0f, 0, scissor);
        }

        // 2. Slot wells (drawn in same background stratum before items/text)
        InGamePalette ig = theme.inGame();
        for (int row = 0; row < 2; row++) {
            int rowY = gridY + row * STEP;
            for (int col = 0; col < CubeState.COLUMNS; col++) {
                int i = row * CubeState.COLUMNS + col;
                int sx = gridX + col * STEP;
                boolean picked = preview.picked() == i;
                Rect slotRect = new Rect(sx, rowY, CELL, CELL);
                int fill;
                int border;
                if (theme.isLight()) {
                    fill = picked
                        ? ColorUtil.withAlpha(theme.primary(), 0.14f)
                        : ColorUtil.withAlpha(theme.surfacePressed(), 0.72f);
                    border = picked ? theme.primary() : theme.edge();
                } else {
                    fill = picked ? ig.bundleSelectedFill() : ig.bundleSlotFill();
                    border = picked ? ig.bundleSelectedBorder() : ig.bundleSlotBorder();
                }
                float bw = picked ? (theme.isHighContrast() ? 2.0f : 1.5f) : 1.0f;
                emitSurface(graphics, slotRect, fill, fill, bw, border, scissor);
                if (picked) {
                    emitSurface(graphics, new Rect(sx, rowY, CELL, 2f), theme.primary(), theme.primary(), 0f, 0, scissor);
                }
            }
        }

        // Footer divider & Tab keycap background
        int footerY = gridY + GRID_HEIGHT + 4;
        emitSurface(graphics, new Rect(x + 1, footerY, cardW - 2, 1f),
            theme.semantics().divider(), theme.semantics().divider(), 0f, 0, scissor);

        boolean empty = items.stream().allMatch(ItemStack::isEmpty);
        int controlsX = x + Math.max(8, (cardW - controlsWidth(items, font)) / 2);
        int controlsY = footerY + 5;
        String opText = Component.translatable(empty ? "bettertools.hint.insert" : "bettertools.hint.actions").getString();
        int opWidth = measureGuiWidth(opText, FontRole.UI_REGULAR, SUB_SIZE, font);
        int tabX = controlsX + 14 + opWidth + 14;
        if (!empty) {
            int divX = controlsX + 14 + opWidth + 6;
            emitSurface(graphics, new Rect(divX, controlsY + 1, 1f, 9f),
                theme.semantics().divider(), theme.semantics().divider(), 0f, 0, scissor);
            emitSurface(graphics, new Rect(tabX, controlsY - 1, 19f, 11f),
                theme.surfaceTopSheen(), theme.surfaceBottomSheen(), 1.0f, theme.buttonEdge(), scissor);
        }

        // Advance stratum so icons, real items, outlines, and FreeType glyphs sit cleanly above SDF surfaces.
        graphics.nextStratum();

        // Header icons & title
        drawIcon(graphics, IconId.TOOLBOX, x + 8, cardY + 6, 11, accentPrimary, false);
        drawText(graphics, font, titleStr, x + 22, cardY + 7, TITLE_SIZE, FontRole.UI_BOLD, theme.ink());
        drawIcon(graphics, IconId.INFO, x + cardW - 17, cardY + 6, 10, theme.muted(), false);

        // Row labels & slot contents
        for (int row = 0; row < 2; row++) {
            int rowY = gridY + row * STEP;
            String rowLabel = Component.translatable(row == 0 ? "bettertools.row.primary" : "bettertools.row.reserve").getString();
            String rowDetail = Component.translatable(row == 0 ? "bettertools.row.primary.detail" : "bettertools.row.reserve.detail").getString();
            drawText(graphics, font, rowLabel, x + 8, rowY + 4, ROW_TITLE_SIZE, FontRole.UI_BOLD, theme.ink());
            drawText(graphics, font, rowDetail, x + 8, rowY + 14, SUB_SIZE, FontRole.UI_REGULAR, theme.muted());
            for (int col = 0; col < CubeState.COLUMNS; col++) {
                int i = row * CubeState.COLUMNS + col;
                int sx = gridX + col * STEP;
                ItemStack item = items.get(i);
                if (item.isEmpty()) {
                    graphics.blit(
                        RenderPipelines.GUI_TEXTURED,
                        ToolOutlineTexture.id(ToolKind.values()[col]),
                        sx + 4,
                        rowY + 4,
                        0,
                        0,
                        16,
                        16,
                        64,
                        64,
                        64,
                        64,
                        ColorUtil.withAlpha(theme.muted(), 0.72f)
                    );
                } else {
                    graphics.item(item, sx + 4, rowY + 4, i);
                    graphics.itemDecorations(font, item, sx + 4, rowY + 4);
                }
            }
        }

        // Footer controls foreground
        drawIcon(graphics, IconId.CURSOR_CLICK, controlsX, controlsY - 1, 11, accentPrimary, false);
        drawText(graphics, font, opText, controlsX + 14, controlsY + 1, SUB_SIZE, FontRole.UI_REGULAR, theme.ink());
        if (!empty) {
            int tabW = measureGuiWidth("Tab", FontRole.UI_SEMIBOLD, SUB_SIZE, font);
            drawText(graphics, font, "Tab", tabX + Math.max(1, (19 - tabW) / 2), controlsY + 1, SUB_SIZE, FontRole.UI_SEMIBOLD, theme.ink());
            String prioText = Component.translatable("bettertools.hint.priority").getString();
            drawText(graphics, font, prioText, tabX + 23, controlsY + 1, SUB_SIZE, FontRole.UI_REGULAR, theme.ink());
        }

        // 3. Selected-tool floating detail bubble
        ItemStack selected = selectedItem(preview, items);
        if (!selected.isEmpty()) {
            renderDetailBubble(preview, selected, font, x, y, cardW, gridX, theme, graphics, scissor);
        }
    }

    private static void renderDetailBubble(
        CubeTooltip preview,
        ItemStack selected,
        Font font,
        int x,
        int y,
        int cardW,
        int gridX,
        UiTheme theme,
        GuiGraphicsExtractor graphics,
        ScreenRectangle scissor
    ) {
        int bubbleW = bubbleWidth(preview, selected, cardW, font);
        int bubbleH = bubbleHeight(selected, bubbleW, font);
        int left = Math.max(x + 6, Math.min(gridX + (preview.picked() % CubeState.COLUMNS) * STEP + 28, x + cardW - bubbleW - 10));
        Rect rect = new Rect(left, y, bubbleW, bubbleH);

        graphics.nextStratum();
        if (!theme.isHighContrast()) {
            emitShadow(graphics, rect, 6f, 0f, 2f, theme.shadow(), scissor);
        }
        int bgTop = theme.isHighContrast()
            ? theme.surface()
            : (theme.isLight() ? 0xF51D242C : 0xF5151B22);
        int bgBot = theme.isHighContrast()
            ? theme.surface()
            : (theme.isLight() ? 0xFA14191F : 0xFA0E1318);
        int accentPrimary = cubeAccentPrimary(theme);
        int accentSecondary = cubeAccentSecondary(theme);
        int border = theme.isHighContrast() ? theme.focus() : accentPrimary;
        emitSurface(graphics, rect, bgTop, bgBot, theme.isHighContrast() ? 1.5f : 1.0f, border, scissor);
        if (!theme.isHighContrast()) {
            emitOrnamentLogical(
                graphics,
                left + 1,
                y + 1,
                bubbleW - 2,
                bubbleH - 2,
                SurfaceOrnamentPayload.auraOnly(
                    SurfaceOrnamentPayload.ROLE_HEADER,
                    accentPrimary,
                    accentSecondary,
                    RodelThemes.DARK,
                    0.50f
                ),
                scissor
            );
        }
        emitSurface(graphics, new Rect(left, y, bubbleW, 2f), accentPrimary, accentSecondary, 0f, 0, scissor);

        graphics.nextStratum();
        int ink = theme.isHighContrast() ? theme.ink() : 0xFFF5F3EE;
        int mutedInk = theme.isHighContrast() ? theme.muted() : 0xFFC2CCD6;
        int textY = y + 5;
        for (String line : wrapText(selected.getHoverName().getString(), bubbleW - 12, FontRole.UI_BOLD, DETAIL_TITLE_SIZE, font)) {
            drawText(graphics, font, line, left + 6, textY, DETAIL_TITLE_SIZE, FontRole.UI_BOLD, ink);
            textY += DETAIL_LINE_H;
        }
        if (selected.isDamageableItem()) {
            int remaining = Math.max(0, selected.getMaxDamage() - selected.getDamageValue());
            float ratio = selected.getMaxDamage() > 0 ? remaining / (float) selected.getMaxDamage() : 1f;
            UiTheme bubbleTheme = theme.isHighContrast() ? theme : RodelThemes.DARK;
            int durColor = ratio > 0.5f
                ? bubbleTheme.semantics().success()
                : (ratio > 0.2f ? bubbleTheme.semantics().warning() : bubbleTheme.semantics().critical());
            String durText = Component.translatable("bettertools.durability", remaining, selected.getMaxDamage()).getString();
            drawText(graphics, font, durText, left + 6, textY, DETAIL_BODY_SIZE, FontRole.UI_SEMIBOLD, durColor);
            textY += DETAIL_LINE_H;
        }
        String roleName = Component.translatable(preview.picked() / CubeState.COLUMNS == 0 ? "bettertools.row.primary" : "bettertools.row.reserve").getString();
        String roleText = Component.translatable("bettertools.detail.role", roleName).getString();
        drawText(graphics, font, roleText, left + 6, textY, DETAIL_BODY_SIZE, FontRole.UI_REGULAR, mutedInk);
    }

    private static ItemStack selectedItem(CubeTooltip preview, NonNullList<ItemStack> items) {
        return preview.picked() < 0 || preview.picked() >= items.size() ? ItemStack.EMPTY : items.get(preview.picked());
    }

    private static int labelWidth(Font font) {
        int r0 = measureGuiWidth(Component.translatable("bettertools.row.primary").getString(), FontRole.UI_BOLD, ROW_TITLE_SIZE, font);
        int r1 = measureGuiWidth(Component.translatable("bettertools.row.reserve").getString(), FontRole.UI_BOLD, ROW_TITLE_SIZE, font);
        int d0 = measureGuiWidth(Component.translatable("bettertools.row.primary.detail").getString(), FontRole.UI_REGULAR, SUB_SIZE, font);
        int d1 = measureGuiWidth(Component.translatable("bettertools.row.reserve.detail").getString(), FontRole.UI_REGULAR, SUB_SIZE, font);
        return Math.max(Math.max(r0, r1), Math.max(d0, d1));
    }

    private static int controlsWidth(NonNullList<ItemStack> items, Font font) {
        boolean empty = items.stream().allMatch(ItemStack::isEmpty);
        String op = Component.translatable(empty ? "bettertools.hint.insert" : "bettertools.hint.actions").getString();
        int w = 14 + measureGuiWidth(op, FontRole.UI_REGULAR, SUB_SIZE, font);
        if (empty) {
            return w;
        }
        String prio = Component.translatable("bettertools.hint.priority").getString();
        return w + 14 + 23 + measureGuiWidth(prio, FontRole.UI_REGULAR, SUB_SIZE, font);
    }

    private static int bubbleWidth(CubeTooltip preview, ItemStack selected, int cardW, Font font) {
        int nameW = measureGuiWidth(selected.getHoverName().getString(), FontRole.UI_BOLD, DETAIL_TITLE_SIZE, font);
        int durW = selected.isDamageableItem()
            ? measureGuiWidth(
                Component.translatable(
                    "bettertools.durability",
                    Math.max(0, selected.getMaxDamage() - selected.getDamageValue()),
                    selected.getMaxDamage()
                ).getString(),
                FontRole.UI_SEMIBOLD,
                DETAIL_BODY_SIZE,
                font
            )
            : 0;
        String roleName = Component.translatable(preview.picked() / CubeState.COLUMNS == 0 ? "bettertools.row.primary" : "bettertools.row.reserve").getString();
        int roleW = measureGuiWidth(Component.translatable("bettertools.detail.role", roleName).getString(), FontRole.UI_REGULAR, DETAIL_BODY_SIZE, font);
        return Math.max(92, Math.min(cardW - 24, Math.max(nameW, Math.max(durW, roleW)) + 14));
    }

    private static int bubbleHeight(ItemStack selected, int bubbleW, Font font) {
        int nameLines = wrapText(selected.getHoverName().getString(), bubbleW - 12, FontRole.UI_BOLD, DETAIL_TITLE_SIZE, font).size();
        int extraLines = selected.isDamageableItem() ? 2 : 1;
        return 10 + (Math.max(1, nameLines) + extraLines) * DETAIL_LINE_H;
    }

    private static int detailHeight(CubeTooltip preview, NonNullList<ItemStack> items, Font font) {
        ItemStack selected = selectedItem(preview, items);
        if (selected.isEmpty()) {
            return 0;
        }
        int cardW = getWidth(preview, items, font);
        int bh = bubbleHeight(selected, bubbleWidth(preview, selected, cardW, font), font);
        return Math.max(0, bh - HEADER + 2);
    }

    private static int measureGuiWidth(String text, FontRole role, float logicalSize, Font fallback) {
        if (text == null || text.isEmpty()) {
            return 0;
        }
        RodelFontEngine ft = RodelFontEngine.get();
        if (ft.isAvailable()) {
            float deviceScale = ft.currentDeviceScale(DESIGN_SCALE);
            return (int) Math.ceil(ft.measureWidth(text, role, logicalSize, deviceScale) * DESIGN_SCALE) + 1;
        }
        return fallback.width(text);
    }

    private static void drawText(
        GuiGraphicsExtractor graphics,
        Font fallback,
        String text,
        int guiX,
        int guiY,
        float logicalSize,
        FontRole role,
        int color
    ) {
        if (text == null || text.isEmpty()) {
            return;
        }
        RodelFontEngine ft = RodelFontEngine.get();
        if (ft.isAvailable()) {
            float deviceScale = ft.currentDeviceScale(DESIGN_SCALE);
            graphics.pose().pushMatrix();
            graphics.pose().scale(DESIGN_SCALE);
            try {
                ft.emitText(graphics, text, guiX / DESIGN_SCALE, guiY / DESIGN_SCALE, logicalSize, role, color, deviceScale);
            } finally {
                graphics.pose().popMatrix();
            }
            return;
        }
        graphics.text(fallback, text, guiX, guiY, color, false);
    }

    private static void drawIcon(
        GuiGraphicsExtractor graphics,
        IconId icon,
        int guiX,
        int guiY,
        int guiSize,
        int color,
        boolean filled
    ) {
        graphics.pose().pushMatrix();
        graphics.pose().scale(DESIGN_SCALE);
        try {
            RodelIcons.draw(graphics, icon, guiX / DESIGN_SCALE, guiY / DESIGN_SCALE, guiSize / DESIGN_SCALE, color, filled, DESIGN_SCALE);
        } finally {
            graphics.pose().popMatrix();
        }
    }

    private static List<String> wrapText(String raw, int maxGuiW, FontRole role, float logicalSize, Font fallback) {
        List<String> out = new ArrayList<>();
        if (raw == null || raw.isEmpty()) {
            return out;
        }
        if (measureGuiWidth(raw, role, logicalSize, fallback) <= maxGuiW) {
            out.add(raw);
            return out;
        }
        StringBuilder current = new StringBuilder();
        for (int i = 0; i < raw.length(); i++) {
            char c = raw.charAt(i);
            if (!current.isEmpty() && measureGuiWidth(current.toString() + c, role, logicalSize, fallback) > maxGuiW) {
                out.add(current.toString().stripTrailing());
                current.setLength(0);
            }
            if (!(current.isEmpty() && Character.isWhitespace(c))) {
                current.append(c);
            }
        }
        if (!current.isEmpty()) {
            out.add(current.toString().stripTrailing());
        }
        return out;
    }

    private static int cubeAccentPrimary(UiTheme theme) {
        if (theme.isHighContrast()) {
            return theme.primary();
        }
        return theme.isLight() ? 0xFFB87616 : 0xFFE6A84C;
    }

    private static int cubeAccentSecondary(UiTheme theme) {
        if (theme.isHighContrast()) {
            return theme.focus();
        }
        return theme.isLight() ? 0xFF286C99 : 0xFF5BA8D8;
    }

    private static void emitOrnamentLogical(
        GuiGraphicsExtractor graphics,
        int guiX,
        int guiY,
        int guiW,
        int guiH,
        SurfaceOrnamentPayload payload,
        ScreenRectangle scissor
    ) {
        if (guiW <= 0 || guiH <= 0) {
            return;
        }
        graphics.pose().pushMatrix();
        graphics.pose().scale(DESIGN_SCALE);
        try {
            Rect logicalRect = new Rect(
                guiX / DESIGN_SCALE,
                guiY / DESIGN_SCALE,
                guiW / DESIGN_SCALE,
                guiH / DESIGN_SCALE
            );
            RodelOrnamentRenderer.emit(graphics, logicalRect, payload, 1f, scissor);
        } finally {
            graphics.pose().popMatrix();
        }
    }

    private static void emitShadow(
        GuiGraphicsExtractor graphics,
        Rect rect,
        float blur,
        float ox,
        float oy,
        int color,
        ScreenRectangle scissor
    ) {
        DrawCommand.Shadow shadow = new DrawCommand.Shadow(rect, 0f, blur, 0f, ox, oy, color, false, true);
        ShadowSdfRenderState state = ShadowSdfRenderState.create(graphics.pose(), shadow, scissor);
        if (state != null) {
            graphics.guiRenderState.addGuiElement(state);
        }
    }

    private static void emitSurface(
        GuiGraphicsExtractor graphics,
        Rect rect,
        int top,
        int bot,
        float borderW,
        int borderColor,
        ScreenRectangle scissor
    ) {
        if (rect.isEmpty()) {
            return;
        }
        DrawCommand.Surface surface = new DrawCommand.Surface(rect, 0f, top, bot, borderW, borderColor, BevelStyle.FLAT, 0, 0, 0);
        SurfaceSdfRenderState state = SurfaceSdfRenderState.create(graphics.pose(), surface, scissor);
        if (state != null) {
            graphics.guiRenderState.addGuiElement(state);
        } else {
            graphics.fill(Math.round(rect.x()), Math.round(rect.y()), Math.round(rect.right()), Math.round(rect.bottom()), top);
        }
    }
}
