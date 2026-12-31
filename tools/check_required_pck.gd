extends SceneTree

# Mounts one PCK into an otherwise empty project and verifies every required
# resource path with ResourceLoader.exists. Missing paths are printed in full
# and produce a non-zero exit code.

func _init() -> void:
	var args := OS.get_cmdline_user_args()
	var pck_path := ""
	var manifest_path := ""
	var out_dir := ""
	var i := 0
	while i < args.size():
		var arg := args[i]
		if arg == "--pck" and i + 1 < args.size():
			pck_path = args[i + 1]
			i += 2
		elif arg == "--manifest" and i + 1 < args.size():
			manifest_path = args[i + 1]
			i += 2
		elif arg == "--out" and i + 1 < args.size():
			out_dir = args[i + 1]
			i += 2
		else:
			i += 1

	if pck_path.is_empty() or manifest_path.is_empty():
		print("ERROR: --pck and --manifest are required")
		quit(2)
		return

	var paths: Array[String] = []
	var manifest := FileAccess.open(manifest_path, FileAccess.READ)
	if manifest == null:
		print("ERROR: cannot read manifest " + manifest_path)
		quit(2)
		return
	while not manifest.eof_reached():
		var line := manifest.get_line().strip_edges()
		if not line.is_empty() and not line.begins_with("#"):
			paths.append(line)
	manifest.close()

	if paths.is_empty():
		print("ERROR: manifest has no required paths")
		quit(2)
		return

	if not ProjectSettings.load_resource_pack(pck_path, false):
		print("ERROR: failed to mount PCK " + pck_path)
		quit(2)
		return

	var missing: Array[String] = []
	var lines: Array[String] = []
	lines.append("PCK=" + pck_path)
	lines.append("REQUIRED=" + str(paths.size()))
	for path in paths:
		if ResourceLoader.exists(path):
			print("OK " + path)
			lines.append("OK " + path)
		else:
			print("MISSING " + path)
			lines.append("MISSING " + path)
			missing.append(path)

	lines.append("MISSING_COUNT=" + str(missing.size()))
	if not out_dir.is_empty():
		var report_path := out_dir.path_join("pck_required_report.txt")
		var report := FileAccess.open(report_path, FileAccess.WRITE)
		if report != null:
			report.store_string("\n".join(lines) + "\n")
			report.close()

	if missing.is_empty():
		print("RESULT PASS checked=" + str(paths.size()) + " missing=0")
		quit(0)
	else:
		for path in missing:
			print("MISSING_REQUIRED_PATH " + path)
		print("RESULT FAIL checked=" + str(paths.size()) + " missing=" + str(missing.size()))
		quit(1)
