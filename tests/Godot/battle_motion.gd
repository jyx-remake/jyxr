extends SceneTree
## Run with --fixed-fps 60 after building the Godot C# host.

var failed := false

func _initialize():
	run.call_deferred()

func check(ok: bool, label: String):
	if not ok:
		failed = true
		push_error(label)

func frames(count: int):
	for i in count:
		await process_frame

func run():
	var unit = load("res://scenes/ui/battle/battle_unit_view.tscn").instantiate()
	root.add_child(unit)
	await process_frame
	var slot = unit.get_node("%AnimationSlot")
	var bar = unit.get_node("%HpBar")
	var shadow = unit.get_node("Shadow")
	var mist = unit.StatusParticlesScene.instantiate()
	var flame = unit.StatusParticlesScene.instantiate()
	check(mist.local_coords and mist.z_index < 0, "particles follow the unit behind the sprite")
	check(mist.material != flame.material, "particle material must be independent per unit")
	mist.free()
	flame.free()
	var aura = unit.StatusRingScene.instantiate()
	var pulse = unit.StatusRingScene.instantiate()
	check(aura.material != pulse.material, "aura and pulse need independent shader parameters")
	check(aura.texture is GradientTexture2D and aura.z_index < 0, "ring has a drawable quad behind combatant")
	aura.free()
	pulse.free()
	var gold = unit.StatusShieldScene.instantiate()
	var ice = unit.StatusShieldScene.instantiate()
	unit.add_child(gold)
	unit.add_child(ice)
	gold.material.set_shader_parameter("tint", Color.GOLD)
	ice.material.set_shader_parameter("tint", Color.LIGHT_BLUE)
	ice.material.set_shader_parameter("progress", 0.5)
	check(gold.material.get_shader_parameter("tint") == Color.GOLD and
		gold.material != ice.material, "shields have independent tint and breathing")
	check(gold.z_index < 0 and gold.texture.get_height() > 170, "shield behind unit, outside HUD")
	gold.free()
	ice.free()
	var skill_view = load("res://scenes/ui/battle/battle_skill_view.tscn")
	var bell = load("res://assets/animation/skill/aoyi_jinzhong.tres")
	unit.PlayTriggerAnimation(skill_view, bell, 0.54, 2.0)
	await frames(6)
	var triggers = unit.get_node("TriggerAnimations")
	var effect = triggers.get_child(0)
	check(is_equal_approx(effect.scale.x, 0.54) and effect.get_node("%Sprite").texture != null,
		"golden bell plays on the target")
	Engine.time_scale = 5
	await frames(10)
	Engine.time_scale = 1
	# process_frame fires after the current frame's scaled delta was computed.
	await process_frame
	check(triggers.get_child_count() == 0 and is_equal_approx(bell.get_animation("default").length, 1.25),
		"one-shot released without changing the shared skill animation")
	var anchor = unit.position
	var hp = bar.global_position
	var foot = shadow.global_position
	slot.position = Vector2(1, -2)
	slot.modulate = Color(0.8, 0.9, 1, 0.75)
	var origin = slot.position
	var tint = slot.modulate

	for direction in [Vector2.RIGHT, Vector2.LEFT, Vector2.DOWN]:
		unit.AnimateAttack(direction, 8.0, 24.0, 0.8)
		await frames(37)
		check((slot.position - origin).dot(direction) < -7, "windup")
		await frames(11)
		check((slot.position - origin).dot(direction) > 20, "lunge")
		check(unit.position == anchor and bar.global_position == hp and shadow.global_position == foot,
			"artwork must move independently of the unit, HP and shadow")
		await frames(15)
		check(slot.position.is_equal_approx(origin), "attack return")

	unit.AnimateHit(Vector2.RIGHT, 7.0, 0.45, 0.18)
	check(slot.modulate.r > tint.r and slot.modulate.a == tint.a, "flash without opacity change")
	await frames(3)
	check(slot.position.x > origin.x + 6, "normal recoil")
	unit.AnimateHit(Vector2.LEFT, 16.0, 0.9, 0.24)
	await frames(4)
	check(slot.position.x < origin.x - 15, "opposite critical hit uses original anchor")
	await frames(15)
	check(slot.position.is_equal_approx(origin) and slot.modulate.is_equal_approx(tint), "hit return")

	unit.AnimateHit(Vector2.UP, 16.0, 0.9, 0.24)
	await frames(2)
	unit.PlayMoveLoop()
	check(slot.position == origin and slot.modulate == tint, "moving cancels hit")
	Engine.time_scale = 5
	unit.AnimateAttack(Vector2.RIGHT, 8.0, 24.0, 0.8)
	await frames(14)
	check(slot.position.is_equal_approx(origin), "accelerated motion")
	Engine.time_scale = 1
	await frames(2)
	check(not unit.is_processing(), "ordinary movement has no sampled history")
	unit.PlayMoveLoop()
	var sprite = unit.get_node("%Sprite")
	var original_material = sprite.material
	unit.SetBodyEffect(Color(0, 1, 0, 0.3), 0.55, Color.GOLD, 1.0)
	var body = sprite.material
	check(body != null and is_equal_approx(body.get_shader_parameter("opacity"), 0.55), "body opacity")
	check(bar.material != body and shadow.material != body, "body effect excludes HUD and shadow")
	await frames(30)
	check(body.get_shader_parameter("pulse") > 0.98, "body pulse peak")
	unit.SetBodyEffect(Color.BLUE, 1.0, Color.GOLD, 1.0)
	check(sprite.material == body and body.get_shader_parameter("pulse") > 0.98, "opacity change preserves pulse")
	unit.AnimateHit(Vector2.RIGHT, 7, 0.5, 0.18)
	await frames(15)
	check(sprite.material == body and slot.modulate.is_equal_approx(tint), "hit preserves body effect")
	Engine.time_scale = 5
	await frames(3)
	check(body.get_shader_parameter("pulse") < 0.05, "body pulse follows battle speed")
	Engine.time_scale = 1
	unit.ClearBodyEffect()
	check(sprite.material == original_material, "body material restored")
	unit.StartAfterimages(2, 0.26, 0.5, Color.SKY_BLUE)
	sprite.scale.x = -1
	for i in 22:
		unit.position.x -= 8
		await frames(1)
	var near = unit.get_node("Afterimage1")
	var far = unit.get_node("Afterimage2")
	check(near.visible and far.visible and near.texture == sprite.texture, "sampled movement poses")
	check(near.material != null and near.self_modulate.a > far.self_modulate.a, "tinted trail fades with distance")
	check(near.global_transform.x.x < 0 and near.global_position.x > sprite.global_position.x and
		far.global_position.x > near.global_position.x, "left facing trail follows behind")
	unit.ResetAfterimages()
	check(not near.visible and not far.visible, "turn clears previous direction")
	Engine.time_scale = 5
	for i in 3:
		unit.position.y += 40
		await frames(1)
	check(near.visible and near.global_position.y < sprite.global_position.y and
		is_equal_approx(near.global_position.x, sprite.global_position.x), "accelerated turn")
	unit.FadeAfterimages(0.15)
	await frames(3)
	check(near.modulate.a < 0.01, "fades on arrival")
	unit.PlayIdle()
	Engine.time_scale = 1
	await frames(2)
	check(not is_instance_valid(near) and not is_instance_valid(far) and not unit.is_processing(), "idle clears trail")
	unit.PlayMoveLoop()
	unit.StartAfterimages(1, 0.5, 0.5, Color.TRANSPARENT)
	await frames(3)
	var plain = unit.get_node("Afterimage1")
	check(plain.visible and plain.material == null, "short step uses original artwork")
	unit.AnimateHit(Vector2.ZERO, 16.0, 0.9, 0.24)
	check(not plain.visible, "interruption clears trail")
	await frames(1)
	check(slot.position.is_equal_approx(origin) and slot.modulate.r > tint.r, "unknown direction only flashes")
	root.remove_child(unit)
	check(slot.position.is_equal_approx(origin) and slot.modulate.is_equal_approx(tint), "exit cancels hit")
	unit.free()
	var exiting = load("res://scenes/ui/battle/battle_unit_view.tscn").instantiate()
	root.add_child(exiting)
	exiting.StartAfterimages(2, 0.26, 0.5, Color.RED)
	exiting.SetBodyEffect(Color.RED, 1.0, Color.GOLD, 1.0)
	exiting.PlayTriggerAnimation(skill_view, bell, 0.54, 2.0)
	var interrupted = exiting.get_node("TriggerAnimations").get_child(0)
	await frames(3)
	root.remove_child(exiting)
	check(exiting.get_node("%Sprite").material == null, "exit clears body material")
	check(not exiting.is_processing() and not exiting.get_node("Afterimage1").visible, "exit clears trail")
	exiting.free()
	await frames(2)
	check(not is_instance_valid(interrupted), "exit releases unfinished trigger animation")
	print("Battle motion: ", "FAIL" if failed else "PASS")
	quit(1 if failed else 0)
