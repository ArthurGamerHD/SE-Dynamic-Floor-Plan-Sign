# SE Icon Studio has no command line. build.sh loads this script into a copy of it as an autoload:
# it opens the mod, runs the studio's own batch render over the mod's blocks and quits.
extends Node

func _enter_tree() -> void:
	var config := get_node("/root/Config")
	config.se_content_path = OS.get_environment("ICON_SE_CONTENT")
	config.se_mediabuild_path = OS.get_environment("ICON_MOD_SDK")

func _ready() -> void:
	while get_tree().current_scene == null or not get_tree().current_scene.is_node_ready():
		await get_tree().process_frame
	var studio := get_tree().current_scene
	var loaded: Dictionary = await studio.fuzzy_search.load_mod_directory(OS.get_environment("ICON_MOD"))
	print("DRIVER: ", loaded.message)
	var blocks: Array = studio.fuzzy_search.get_all_blocks().filter(
		func(block): return not str(block.get("mod_root_path", "")).is_empty())
	print("DRIVER: %d blocks" % blocks.size())
	if not blocks.is_empty():
		studio.render_manager.batch_ui.run_requested.emit(blocks, [], false)
		await studio.render_manager.batch_finished
	get_tree().quit()
