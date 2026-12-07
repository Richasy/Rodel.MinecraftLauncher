package dev.richasy.worldreroll.rodelui;

import dev.richasy.worldreroll.RerollController;
import dev.richasy.worldreroll.RerollConfirmScreen;
import dev.richasy.worldreroll.RerollFailureScreen;
import dev.richasy.worldreroll.RerollLook;
import dev.richasy.worldreroll.RerollSettingsScreen;
import dev.richasy.worldreroll.VillageProgressScreen;
import io.github.richasy.rodel.ui.core.layout.FlexAlign;
import io.github.richasy.rodel.ui.core.layout.Justify;
import io.github.richasy.rodel.ui.core.scene.FontRole;
import io.github.richasy.rodel.ui.core.scene.IconId;
import io.github.richasy.rodel.ui.core.scene.SurfaceOrnamentPayload;
import io.github.richasy.rodel.ui.core.theme.ColorUtil;
import io.github.richasy.rodel.ui.core.theme.RodelThemes;
import io.github.richasy.rodel.ui.core.theme.ThemeMode;
import io.github.richasy.rodel.ui.core.theme.UiTheme;
import io.github.richasy.rodel.ui.core.widget.Box;
import io.github.richasy.rodel.ui.core.widget.SurfacePanel;
import io.github.richasy.rodel.ui.core.widget.Ui;
import io.github.richasy.rodel.ui.mc.api.RodelScreenHost;
import io.github.richasy.rodel.ui.mc.api.RodelUiExtensions;
import io.github.richasy.rodel.ui.mc.config.RodelUiConfig;
import net.minecraft.client.Minecraft;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.gui.screens.Screen;
import net.minecraft.network.chat.Component;

import java.util.function.Function;

/** Shared Rodel UI extension registration and architectural modal helpers for World Reroll. */
public final class RodelWorldRerollSupport {
    private RodelWorldRerollSupport() {}

    public static void registerExtensions() {
        RodelUiExtensions.registerPauseAction(
            RodelUiExtensions.PauseMenuAction.of(
                "worldreroll-reroll",
                () -> Component.translatable("worldreroll.button"),
                IconId.REFRESH,
                RerollController::available,
                () -> Component.translatable("worldreroll.tooltip"),
                parent -> {
                    Minecraft client = Minecraft.getInstance();
                    if (RerollController.available(client)) {
                        client.gui.setScreen(RerollSettingsScreen.create(parent));
                    }
                }
            )
        );
    }

    public static RerollSettingsScreen createSettingsScreen(Screen parent) {
        return new RodelRerollSettingsScreen(parent);
    }

    public static RerollConfirmScreen createConfirmScreen(
        Screen parent,
        RerollLook look,
        Component title,
        Component message,
        String acceptKey,
        String cancelKey,
        Runnable accept
    ) {
        return new RodelRerollConfirmScreen(parent, look, title, message, acceptKey, cancelKey, accept);
    }

    public static RerollFailureScreen createFailureScreen(Screen parent, Runnable retry, Runnable back, Runnable abandon) {
        return new RodelRerollFailureScreen(parent, retry, back, abandon);
    }

    public static VillageProgressScreen createProgressScreen(Component message, Runnable cancel) {
        return new RodelVillageProgressScreen(message, cancel);
    }

    static ThemeMode preferredMode() {
        return RodelUiConfig.get().preferredThemeMode();
    }

    static int explorationAccentPrimary(UiTheme theme) {
        if (theme.isHighContrast()) {
            return theme.primary();
        }
        return theme.isLight() ? 0xFF059669 : 0xFF34D399;
    }

    static int explorationAccentSecondary(UiTheme theme) {
        if (theme.isHighContrast()) {
            return theme.focus();
        }
        return theme.isLight() ? 0xFFC48418 : 0xFFF5B841;
    }

    static SurfacePanel ornamentedPanel(
        String id,
        float width,
        Function<UiTheme, Integer> primaryAccent,
        Function<UiTheme, Integer> secondaryAccent,
        float auraIntensity,
        float motifIntensity
    ) {
        return Ui.panel()
            .id(id)
            .localBlur(true)
            .elevatedShadow(true)
            .ornament(SurfaceOrnamentPayload.MOTIF_NAUTICAL_CHART, SurfaceOrnamentPayload.ROLE_HERO)
            .ornamentColors(primaryAccent, secondaryAccent)
            .ornamentIntensities(auraIntensity, motifIntensity)
            .topCrownBar(true)
            .column()
            .width(width);
    }

    static boolean renderTransparentInGameBackground(Minecraft minecraft, GuiGraphicsExtractor graphics, int width, int height) {
        if (RodelScreenHost.isHighContrast(minecraft)) {
            graphics.fill(0, 0, width, height, RodelThemes.HIGH_CONTRAST.surface());
            return true;
        }
        return minecraft != null && minecraft.level != null;
    }

    static Box modalBackdropStage(SurfacePanel panel, boolean compact) {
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

    static Box framedIcon(IconId icon, Function<UiTheme, Integer> accentColor) {
        return Ui.box()
            .size(34f, 34f)
            .shrink(0f)
            .alignItems(FlexAlign.CENTER)
            .justifyContent(Justify.CENTER)
            .background(t -> t.isHighContrast()
                ? t.surface()
                : ColorUtil.withAlpha(accentColor.apply(t), t.isLight() ? 0.12f : 0.18f))
            .border(1f, t -> t.isHighContrast()
                ? accentColor.apply(t)
                : ColorUtil.withAlpha(accentColor.apply(t), 0.45f))
            .children(Ui.icon(icon).iconSize(17f).color(accentColor));
    }

    static Box hairline() {
        return Ui.box()
            .widthPercent(1f)
            .height(1f)
            .shrink(0f)
            .background(t -> t.semantics().divider());
    }

    static Box headerRow(IconId icon, String titleText, Function<UiTheme, Integer> accentColor, Box trailing) {
        Box row = Ui.row()
            .widthPercent(1f)
            .minHeight(58f)
            .shrink(0f)
            .padding(20f, 12f, 20f, 12f)
            .gap(12f)
            .alignItems(FlexAlign.CENTER)
            .children(
                framedIcon(icon, accentColor),
                Ui.label(titleText)
                    .fontRole(FontRole.UI_BOLD)
                    .fontSize(17f)
                    .grow(1f)
                    .minWidth(0f)
            );
        if (trailing != null) {
            row.add(trailing);
        }
        return row;
    }
}
