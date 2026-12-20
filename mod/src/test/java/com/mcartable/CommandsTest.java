package com.mcartable;

import com.mojang.brigadier.CommandDispatcher;
import com.mojang.brigadier.tree.ArgumentCommandNode;
import com.mojang.brigadier.tree.CommandNode;
import net.minecraft.commands.CommandSourceStack;
import net.minecraft.commands.arguments.SerializableArgument;
import org.junit.jupiter.api.BeforeAll;
import org.junit.jupiter.api.Test;

import static org.junit.jupiter.api.Assertions.*;

class CommandsTest {
	@BeforeAll
	static void bootstrap() {
		net.minecraft.SharedConstants.tryDetectVersion();
		net.minecraft.server.Bootstrap.bootStrap();
	}

	@Test
	void artableCommandTreeBuilds() {
		CommandDispatcher<CommandSourceStack> dispatcher = new CommandDispatcher<>();
		new ArTableMod().registerCommands(dispatcher);
		var root = dispatcher.getRoot().getChild("artable");
		assertNotNull(root);
		for (String sub : new String[] {"info", "scan", "origin", "settings", "get", "set", "password", "area"}) {
			assertNotNull(root.getChild(sub), sub);
		}
		checkArguments(root);
	}

	/**
	 * In the game, Fabric refuses argument types the game cannot send to clients, and the world then fails to
	 * load ("Errors in the currently selected data pack"). Tests run without that check, so do it here.
	 */
	@Test
	void plainBrigadierTypesWouldBeRefused() {
		assertThrows(UnsupportedOperationException.class,
				() -> SerializableArgument.castOrThrow(com.mojang.brigadier.arguments.StringArgumentType.word()));
	}

	private static void checkArguments(CommandNode<CommandSourceStack> node) {
		if (node instanceof ArgumentCommandNode<CommandSourceStack, ?> arg) {
			assertDoesNotThrow(() -> SerializableArgument.castOrThrow(arg.getType()), arg.getName());
			if (arg.getCustomSuggestions() != null) {
				// Fabric refuses suggestion providers the game did not make, the same way
				assertDoesNotThrow(() -> net.minecraft.commands.suggestions.CustomSuggestion.castOrThrow(arg.getCustomSuggestions()),
						arg.getName() + " suggestions");
			}
		}
		for (CommandNode<CommandSourceStack> child : node.getChildren()) {
			checkArguments(child);
		}
	}
}
