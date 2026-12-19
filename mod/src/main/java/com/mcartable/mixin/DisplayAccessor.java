package com.mcartable.mixin;

import com.mojang.math.Transformation;
import net.minecraft.world.entity.Display;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.gen.Invoker;

/** The setters display entities use when loading from NBT are private; the floating head needs them. */
@Mixin(Display.class)
public interface DisplayAccessor {
	@Invoker("setTransformation")
	void artable$setTransformation(Transformation transformation);

	/** How many ticks the client spends gliding to each new position and rotation (0..59). */
	@Invoker("setPosRotInterpolationDuration")
	void artable$setPosRotInterpolationDuration(int ticks);

	/** View distance multiplier; 1 is the default for display entities. */
	@Invoker("setViewRange")
	void artable$setViewRange(float range);
}
