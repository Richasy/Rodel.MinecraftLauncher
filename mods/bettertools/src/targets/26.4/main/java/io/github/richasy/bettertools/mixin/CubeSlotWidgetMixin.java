package io.github.richasy.bettertools.mixin;

import io.github.richasy.bettertools.client.CubeMouseActions;
import net.minecraft.client.gui.components.inventory.SlotWidget;
import net.minecraft.world.inventory.ContainerInput;
import net.minecraft.world.inventory.Slot;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.Shadow;
import org.spongepowered.asm.mixin.Unique;
import org.spongepowered.asm.mixin.injection.At;
import org.spongepowered.asm.mixin.injection.Inject;
import org.spongepowered.asm.mixin.injection.callback.CallbackInfo;
import org.spongepowered.asm.mixin.injection.callback.CallbackInfoReturnable;

/** Opts cubes into MC 26.4's SlotWidget scroll, click and hover-exit lifecycle alongside native bundles. */
@Mixin(SlotWidget.class)
public abstract class CubeSlotWidgetMixin {
    @Shadow public abstract Slot slot();
    @Unique private final CubeMouseActions bettertools$mouseActions = new CubeMouseActions();

    @Inject(method = "mouseScrolled", at = @At("HEAD"), cancellable = true)
    private void bettertools$scroll(double mouseX, double mouseY, double scrollX, double scrollY, CallbackInfoReturnable<Boolean> cir) {
        Slot current = slot();
        if (current.hasItem() && bettertools$mouseActions.matches(current)
                && bettertools$mouseActions.onMouseScrolled(scrollX, scrollY, current.index, current.getItem())) {
            cir.setReturnValue(true);
        }
    }

    @Inject(method = "clickSlot", at = @At("HEAD"))
    private void bettertools$click(ContainerInput input, CallbackInfo ci) {
        Slot current = slot();
        if (current.hasItem() && bettertools$mouseActions.matches(current)) {
            bettertools$mouseActions.onSlotClicked(current, input);
        }
    }

    @Inject(method = "onStopHovering", at = @At("HEAD"))
    private void bettertools$stopHovering(CallbackInfo ci) {
        Slot current = slot();
        if (current.hasItem() && bettertools$mouseActions.matches(current)) {
            bettertools$mouseActions.onStopHovering(current);
        }
    }
}
