package com.mcartable.mixin.client;

import net.minecraft.client.model.geom.ModelPart;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.gen.Accessor;

import java.util.List;
import java.util.Map;

/** A model part's boxes and named children, to send entity models to viewers. Client only. */
@Mixin(ModelPart.class)
public interface ModelPartAccessor {
	@Accessor("cubes")
	List<ModelPart.Cube> artable$cubes();

	@Accessor("children")
	Map<String, ModelPart> artable$children();
}
