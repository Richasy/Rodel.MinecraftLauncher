package io.github.richasy.bettertools.mixin;

import io.github.richasy.bettertools.client.ClientCubeTooltip;
import io.github.richasy.bettertools.client.CubeTooltipLook;
import java.util.List;
import net.minecraft.client.gui.Font;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.gui.screens.inventory.tooltip.ClientTooltipComponent;
import net.minecraft.client.gui.screens.inventory.tooltip.ClientTooltipPositioner;
import net.minecraft.resources.Identifier;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.injection.At;
import org.spongepowered.asm.mixin.injection.ModifyVariable;

/** Selects appearance through native tooltip arguments; never writes tooltip styles onto the real item. */
@Mixin(GuiGraphicsExtractor.class)
public abstract class CubeTooltipAppearanceMixin {
    @ModifyVariable(
        method = "setTooltipForNextFrameInternal(Lnet/minecraft/client/gui/Font;Ljava/util/List;IILnet/minecraft/client/gui/screens/inventory/tooltip/ClientTooltipPositioner;Lnet/minecraft/resources/Identifier;ZI)V",
        at = @At("HEAD"),
        argsOnly = true,
        ordinal = 0
    )
    private Identifier bettertools$style(Identifier original, Font font, List<ClientTooltipComponent> components,
            int x, int y, ClientTooltipPositioner positioner, Identifier style, boolean focused, int linesBeforeExtraSpace) {
        return findCubeTooltip(components) != null ? CubeTooltipLook.STYLE : original;
    }

    @ModifyVariable(
        method = "setTooltipForNextFrameInternal(Lnet/minecraft/client/gui/Font;Ljava/util/List;IILnet/minecraft/client/gui/screens/inventory/tooltip/ClientTooltipPositioner;Lnet/minecraft/resources/Identifier;ZI)V",
        at = @At("HEAD"),
        argsOnly = true,
        ordinal = 0
    )
    private List<ClientTooltipComponent> bettertools$components(List<ClientTooltipComponent> original) {
        ClientTooltipComponent cube = findCubeTooltip(original);
        return cube != null ? List.of(cube) : original;
    }

    private static ClientTooltipComponent findCubeTooltip(List<ClientTooltipComponent> components) {
        for (ClientTooltipComponent component : components) {
            if (component instanceof ClientCubeTooltip) return component;
        }
        return null;
    }
}
