package com.mcartable.mixin;

import com.mcartable.RegionStreamer;
import net.minecraft.core.BlockPos;
import net.minecraft.world.level.block.state.BlockState;
import net.minecraft.world.level.chunk.LevelChunk;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.injection.At;
import org.spongepowered.asm.mixin.injection.Inject;
import org.spongepowered.asm.mixin.injection.callback.CallbackInfoReturnable;

/**
 * Every block state change in a loaded chunk goes through {@code LevelChunk.setBlockState},
 * whatever caused it (players, pistons, explosions, fluids, commands). It returns the old state,
 * or null when nothing changed.
 */
@Mixin(LevelChunk.class)
public abstract class LevelChunkMixin {
	@Inject(method = "setBlockState", at = @At("RETURN"))
	private void artable$onSetBlockState(BlockPos pos, BlockState state, int flags, CallbackInfoReturnable<BlockState> cir) {
		if (cir.getReturnValue() != null) {
			RegionStreamer.onBlockChanged(((LevelChunk) (Object) this).getLevel(), pos);
		}
	}
}
