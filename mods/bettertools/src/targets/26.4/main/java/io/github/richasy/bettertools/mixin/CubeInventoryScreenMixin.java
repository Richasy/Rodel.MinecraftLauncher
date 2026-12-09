package io.github.richasy.bettertools.mixin;

import com.mojang.blaze3d.platform.InputConstants;
import io.github.richasy.bettertools.client.CubeMouseActions;
import net.minecraft.client.gui.components.inventory.SlotWidget;
import net.minecraft.client.gui.screens.inventory.AbstractContainerScreen;
import net.minecraft.client.input.KeyEvent;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.Shadow;
import org.spongepowered.asm.mixin.injection.At;
import org.spongepowered.asm.mixin.injection.Inject;
import org.spongepowered.asm.mixin.injection.callback.CallbackInfoReturnable;

/** Consumes Tab priority swap on the active hovered or keyboard-focused slot widget without replacing the inventory screen. */
@Mixin(AbstractContainerScreen.class)
public abstract class CubeInventoryScreenMixin {
    @Shadow protected abstract SlotWidget getHoveredSlot();
    @Shadow protected abstract SlotWidget getFocusedSlotWidget();

    @Inject(method = "keyPressed", at = @At("HEAD"), cancellable = true)
    private void bettertools$swap(KeyEvent event, CallbackInfoReturnable<Boolean> cir) {
        if (event.key() != InputConstants.KEY_TAB) return;
        SlotWidget active = getHoveredSlot();
        if (active == null) active = getFocusedSlotWidget();
        if (active != null && CubeMouseActions.swapSelected(active.slot())) {
            cir.setReturnValue(true);
        }
    }
}
