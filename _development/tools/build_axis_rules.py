"""从独立 AKEData 目录提取模拟所需的数值，正常构建和运行无需上游工程。"""
import argparse
import json
from pathlib import Path

# schema 4 的公开干员标识、技能分组和游戏模板的对应关系。
ROUTES = """
endministrator chr_0003_endminf 5 finisher=power_attack2
perlica chr_0004_pelica 4
chen-qianyu chr_0005_chen 5
wulfgard chr_0006_wolfgd 4
arclight chr_0007_ikut 5
ember chr_0009_azrila 4
xaihi chr_0011_seraph 5
avywenna chr_0012_avywen 5
gilberta chr_0013_aglina 4
snowshine chr_0014_aurora 3
lifeng chr_0015_lifeng 4 basicAttack=attack1,attack2,attack3,attack5
laevatain chr_0016_laevat 5 enhancedBasicAttack=ult_attack1,ult_attack2,ult_attack3,ult_attack4 enhancedBattleSkill=normal_skill_during_ult
yvonne chr_0017_yvonne 5 enhancedBasicAttack=ult_attack1_1,ult_attack2_1,ult_attack2_2,ult_attack3_1,ult_attack3_2,ult_attack_end
da-pan chr_0018_dapan 4
akekuri chr_0019_karin 4
catcher chr_0020_meurs 4
estella chr_0021_whiten 4
fluorite chr_0022_bounda 5 basicAttack=attack1,attack2,attack3,attack4,attack4_1
antal chr_0023_antal 4
alesh chr_0024_deepfin 5
ardelia chr_0025_ardelia 4
last-rite chr_0026_lastrite 4
tangtang chr_0027_tangtang 5
rossi chr_0028_wulfa 5 comboSkill=combo_2_skill,combo_3_skill
pogranichnik chr_0029_pograni 5
zhuang-fangyi chr_0030_zhuangfy 5 enhancedBattleSkill=normal_skill_ult enhancedComboSkill=combo_skill_ult enhancedBasicAttack=attack1_ult,attack2_ult,attack3_ult
mifu chr_0031_mifu 4 finisher=powerattack battleSkill=normalskill_1,normalskill_2,normalskill_3
arcane chr_0032_lizhiyan 5 ultimate=ultimate_skill,ultimate_skill2
camille chr_0033_camille 5 replacementBattleSkill=normal_skill_2
typhoeus chr_0034_typhoea 5 enhancedBasicAttack=floating_attack1,floating_attack2,floating_attack3,floating_attack4,floating_attack5 battleSkill=normal_skill_floating_start floatingComboSkill=combo_skillfloating ultimate=ultimate_skillfloating
liino chr_0035_liino 5 stanceTermination=normal_skill_end
si chr_0036_jsspsi 5 battleSkill=normal_skill,normal_skill_1,normal_skill_2
minghe chr_0037_minghe 5 finisher=powerattack battleSkill=normalskill_1,normalskill_2
purrchena chr_0038_purrche 3 battleSkill=normal_skill,normal_skill_counter
mimino chr_0039_mimino 5 battleSkill=normal_skill,normal_skillcombo
kay chr_0040_sweetpie 5
"""
DEFAULTS = dict(battleSkill="normal_skill", comboSkill="combo_skill", ultimate="ultimate_skill",
                finisher="power_attack", plungingAttack="plunging_attack_end")


def read(file):
    return json.loads(file.read_text(encoding="utf-8"))


def nodes(value):
    if isinstance(value, dict):
        if value.get("isEnable") is False:
            return
        yield value
        for item in value.values():
            yield from nodes(item)
    if isinstance(value, list):
        for item in value:
            yield from nodes(item)


def parameters(field, levels):
    if not field.get("useBlackboardKey"):
        return [field.get("value", 0)]
    key = field["blackboardKey"]
    return [round(level.get(key, 0), 6) for level in levels]


def impacts(root, skill, levels, offset=0, projectile=False):
    levels = [level.copy() for level in levels]
    for step in sorted(skill["actionGroupData"]["timelineActions"], key=lambda t: t["_startFrame"]):
        actions = list(nodes(step))
        frame = offset + step["_startFrame"]
        status = ""
        for action in actions:
            kind = action.get("$type", "").split("+")[0].split(".")[-1]
            if kind in ("AirborneAction", "KnockDownAction", "CrushAction", "FractureAction"):
                status = kind.removesuffix("Action")
            if kind == "SpellInfliction":
                status = action["inflictionType"]
            if action.get("buffId") == "buff_common_pulse_pulse_conduct_triggered":
                status = "Conduct"
        emitted = set()
        for action in actions:
            if "SimpleCalcBBAction" in action.get("$type", "") and action["operation"] == "Multiply":
                for level in levels:
                    a, b = (parameters(action[k], [level])[0] for k in ("value1", "value2"))
                    level[action["key"]] = a * b
            child = action.get("projectileSkillId") if action.get("castSkillOnHit") else None
            if not child and action.get("castSkillOnReach"):
                child = action.get("skillIdOnReach")
            if not child:
                child = action.get("abilityEntitySkillId")
            if child and not projectile and child not in emitted:
                emitted.add(child)
                path = root / "SkillData" / (child + ".json")
                if path.exists():
                    delay = 0 if action.get("abilityEntitySkillId") else 3
                    yield from impacts(root, read(path), levels, frame + delay, True)
            units = action.get("damageUnits", [])
            poise = next((parameters(u.get("poiseCalculation", {}).get("value", {}), levels)
                          for u in units if u["damageAttributeType"] == "Poise"), [0])
            for unit in units:
                if unit.get("damageAttributeType") != "Hp":
                    continue
                formula = unit if unit.get("simpleCalculation") else unit.get("atkCalculation") or unit
                scale = parameters(formula.get("atkScale", {}), levels)
                if "BreakingAttackCalculation" in formula.get("$type", ""):
                    weights = parameters(formula["multiplier"], levels)
                    scale = [value * weights[min(i, len(weights) - 1)] for i, value in enumerate(scale)]
                identity = (tuple(scale), unit["damageType"])
                if not any(scale) or identity in emitted:
                    continue
                emitted.add(identity)
                yield dict(Frame=frame, Element=unit["damageType"], Scale=scale, Poise=poise,
                           Status=status, Projectile=projectile)
                status = ""
                poise = [0]


# 无法直接展开的范围、召唤和弹道动作。帧偏移取单目标近身对照，
# 倍率只引用同一技能的等级参数，避免把特定面板的伤害或异常附加段写入规则表。
# 同一动作内存在互斥的强化、破碎、目标数量等分支时，只展开无额外条件的基础段。
BASE_BRANCH = {
    "aurora_normal_skill": 0, "meurs_normal_skill": 0,  # 需要受到攻击才触发反击
    "zhuangfy_attack1_ult": 1, "ardelia_normal_skill": 1, "deepfin_combo_skill": 2,
    "endminf_ultimate_skill": 1, "wolfgd_normal_skill": 3, "ikut_normal_skill": 2,
    "laevat_normal_skill_during_ult": 2, "yvonne_ult_attack_end": 1, "zhuangfy_attack2_ult": 1,
}

INDIRECT = {
    "tangtang_normal_skill": ("Cryst", {
        "atk_scale_1": [27, 30, 33, 36, 39], "display_atk_scale2": [23, 31, 39, 47, 55, 62, 70, 78, 86, 94, 102, 109]}),
    "purrche_ultimate_skill": ("Physical", {
        "atk_scale": [82], "atk_scale_ult": [86], "atk_scale_blackhole_dot": [83, 98, 113, 129],
        "atk_scale_blackhole_end": [139]}),
    "mimino_ultimate_skill": ("Physical", {
        "atk_scale": [62], "atk_scale2": [88, 90, 93, 96, 99, 102, 105, 108, 111, 114, 117, 120, 123, 126, 129, 133, 136, 139] * 2}),
    "aurora_ultimate_skill": ("Cryst", {"atk_scale": [62], "atk_scale_loop": range(80, 216, 15)}),
    "laevat_normal_skill": ("Fire", {"atk_scale": [22], "atk_scale_2": [29, 33, 37, 41, 45, 49, 54, 58, 62, 66]}),
    "dapan_ultimate_skill": ("Physical", {"atk_scale_loop": range(42, 63, 4), "atk_scale_end": [80]}),
    "typhoea_combo_skill": ("Natural", {"atk_scale": [38, 42, 45, 46, 47, 49, 51], "atk_scale_persistent": range(38, 209, 10)}),
    "typhoea_combo_skillfloating": ("Natural", {"atk_scale": [46, 46, 50, 51, 52, 54, 56], "atk_scale_persistent": range(46, 217, 10)}),
    "wolfgd_combo_skill": ("Fire", {"atk_scale": [26]}),
    "laevat_combo_skill": ("Fire", {"atk_scale": [41]}),
    "yvonne_normal_skill": ("Cryst", {"atk_scale": [27]}),
    "yvonne_combo_skill": ("Cryst", {"atk_scale_tick": [24, 47, 69, 92], "atk_scale_boom": [128]}),
    "whiten_ultimate_skill": ("Physical", {"atk_scale": [54]}),
    "bounda_normal_skill": ("Natural", {"atk_scale": [106]}),
    "deepfin_ultimate_skill": ("Cryst", {"atk_scale": [90]}),
    "ardelia_ultimate_skill": ("Natural", {"atk_scale": [102, 114, 126, 138, 148, 160, 172, 184]}),
    "wulfa_combo_3_skill": ("Physical", {"atk_scale_s": [15]}),
    "wulfa_ultimate_skill": ("Fire", {
        "atk_scale_1": [63, 65, 66, 69, 71, 74, 75, 77, 78, 80, 83, 84, 87, 88, 90, 92, 94, 96, 97, 99, 102, 103, 106, 108, 111],
        "atk_scale_2": [122], "atk_scale_3": [131]}),
    "zhuangfy_normal_skill": ("Pulse", {"atk_scale": [28]}),
    "zhuangfy_normal_skill_ult": ("Pulse", {"atk_scale": [32]}),
    "lizhiyan_combo_skill": ("Natural", {"atk_scale_touch": [15], "atk_scale_boom": [150]}),
    "camille_normal_skill": ("Fire", {"atk_scale": [14]}),
    "typhoea_ultimate_skillfloating": ("Natural", {"atk_scale_main": [63]}),
    "liino_normal_skill": ("Pulse", {"atk_scale": [33, 34, 34, 35, 35, 35], "atk_scale_2": [76, 77, 79, 81, 84, 85]}),
    "liino_ultimate_skill": ("Pulse", {
        "atk_scale": [93, 96, 99, 101, 105, 106, 107, 108, 109, 112] * 2,
        "atk_scale_2": [123], "atk_scale_3": [80, 125, 170, 215, 260]}),
    "jsspsi_normal_skill": ("Cryst", {"atk_scale": [15]}),
    "jsspsi_combo_skill": ("Cryst", {"atk_scale": range(14, 42, 3), "atk_scale2": [49]}),
    "jsspsi_ultimate_skill": ("Cryst", {"atk_scale": [63, 66, 70, 73, 77, 80, 84, 88], "atk_scale_2": [100]}),
    "purrche_combo_skill": ("Physical", {"atk_scale_boom": [71]}),
    "mimino_normal_skillcombo": ("Physical", {"atk_scale": [10]}),
    "sweetpie_combo_skill": ("Natural", {"atk_scale": [25]}),
}


def indirect_hits(name, levels):
    element, offsets = INDIRECT[name]
    count = 6 if name.startswith("zhuangfy_") else 1
    for param, frames in offsets.items():
        divisor = len(frames) if name.startswith("typhoea_combo_skill") or param == "display_atk_scale2" else 1
        scale = [round(level[param] * count / divisor, 8) for level in levels]
        for frame in frames:
            status = "Airborne" if name == "mimino_ultimate_skill" and frame == 62 else ""
            if name == "dapan_ultimate_skill" and frame == 80:
                status = "KnockDown"
            poise = [level.get("poise", 0) for level in levels] if param == "atk_scale" and frame == frames[0] else [0]
            yield dict(Frame=frame, Element=element, Scale=scale, Poise=poise, Status=status, Projectile=True)


def build(root):
    characters = read(root / "CharacterTable.json")
    patches = read(root / "SkillPatchTable.json")
    for row in ROUTES.strip().splitlines():
        slug, key, count, *changes = row.split()
        groups = dict(DEFAULTS, basicAttack=",".join(f"attack{i+1}" for i in range(int(count))))
        groups.update(change.split("=") for change in changes)
        char = characters[key]
        panel = {}
        for record in char["attributes"]:
            attrs = {v["attrType"]: v["attrValue"] for v in record["Attribute"]["attrs"]}
            if 1 <= attrs[0] <= 90:
                panel[int(attrs[0])] = [int(attrs[i]) for i in (2, 39, 40, 41, 42)]
        skills = {}
        for group, suffixes in groups.items():
            for suffix in suffixes.split(","):
                name = key + "_" + suffix
                skill = read(root / "SkillData" / (name + ".json"))
                patch = patches.get(name, {}).get("SkillPatchDataBundle", [])
                levels = [{p["key"]: p.get("value", p.get("valueDouble", 0)) for p in entry["blackboard"]} for entry in patch or [skill]]
                cost = patch[0] if patch else {}
                hits = list(impacts(root, skill, levels))
                route = name[9:]
                inferred = route in INDIRECT or route in BASE_BRANCH
                if route == "whiten_combo_skill" and len(hits) == 2:
                    # 仅目标冻结时增强，常规路径保留击飞和基础段。
                    hits[1]["Status"] = hits[0]["Status"]
                    hits = hits[1:]
                    inferred = True
                if route in BASE_BRANCH:
                    hits = hits[:BASE_BRANCH[route]]
                if route in INDIRECT:
                    hits = list(indirect_hits(name[9:], levels))
                # 同一连携中的多个分支由消耗层数选择，不能当成连续三轮攻击。
                if name == "chr_0029_pograni_combo_skill":
                    hits = [hit for hit in hits if hit["Frame"] < 200]
                if name == "chr_0031_mifu_normalskill_3":
                    hits = [dict(Frame=26, Element="Physical", Scale=[level["atk_scale"] for level in levels],
                                 Poise=[levels[0]["poise"]], Status="", Projectile=False)]
                stop = 0
                for step in skill["actionGroupData"]["timelineActions"]:
                    for action in nodes(step):
                        if "UltimateTimeAction" in action.get("$type", ""):
                            stop = step["_endFrame"]
                        if action.get("layer") == "Global" and action.get("curveKey") == "ComboSkill":
                            stop = round(action["duration"]["value"] * 30)
                energy = [levels[-1].get("atb", 0)] if group == "basicAttack" else []
                if name in ("chr_0029_pograni_normal_skill", "chr_0029_pograni_combo_skill"):
                    energy = [levels[-1][f"atb{i}"] for i in range(1, 5)]
                skills[name] = dict(Indirect=inferred, Stop=stop, Recovery=energy, Group=group, Duration=skill["durationFrame"],
                                    Cost=cost.get("costValue", 0) if cost.get("costType") == 1 else 0,
                                    Hits=sorted(hits, key=lambda h: h["Frame"]))
        yield dict(Slug=slug, Key=key, Weapon=char["weaponType"], Main=char["mainAttrType"]-38,
                   Sub=char["subAttrType"]-38, Panel=panel, Skills=skills)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    rules = list(build(parser.parse_args().root))
    target = Path(__file__).resolve().parents[2] / "_internal/dotnet/Runtime/Resources/axis_rules.json"
    target.write_text("[\n" + ",\n".join(json.dumps(item, separators=(",", ":")) for item in rules)
                      + "\n]\n", encoding="utf-8", newline="\n")
    print(len(rules), "operators,", sum(len(r["Skills"]) for r in rules), "skills")
