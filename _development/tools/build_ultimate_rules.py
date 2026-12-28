"""从本地 AKEData 表提取终结技费用，和指定 Endaxis 数据交叉核对。仅用于开发。"""
import argparse
import json
import re
from pathlib import Path

RUNTIME = Path(__file__).resolve().parents[2] / '_internal/dotnet/Runtime/Resources'


def read(path):
    return json.loads(path.read_bytes())


def rules(tables, effects, axis):
    patches = read(tables / 'SkillPatchTable.json')
    potentials = read(tables / 'CharacterPotentialTable.json')
    characters = read(tables / 'CharacterTable.json')
    operators = read(RUNTIME / 'axis_rules.json')
    records = {}
    for op in operators:
        key = op['Key']
        skills = [k for k, v in op['Skills'].items() if v['Group'] == 'ultimate']
        amounts = set()
        for skill in skills:
            levels = patches[skill]['SkillPatchDataBundle']
            if not levels or any(r['costType'] != 0 or r['costValue'] <= 0 for r in levels):
                raise ValueError(f'终结技消耗需要复核 {skill}')
            amounts.update(r['costValue'] for r in levels)
        text = (axis / 'src/data/operators' / (op['Slug'] + '.generated.ts')).read_text(encoding='utf8')
        other = {float(s) for s in re.findall(r"costs:\s*\[\s*\{\s*resource:\s*'ultimateEnergy',\s*value:\s*([\d.]+)", text)}
        if len(amounts) != 1 or amounts != other:
            raise ValueError(f'费用不一致 {key} {amounts} {other}')
        modifiers = set()
        for tier in potentials[key]['potentialUnlockBundle']:
            for effect in effects[tier['potentialEffectId']]['dataList']:
                change = effect['skillParamModifier']
                if change['skillId'] not in skills or change['paramType'] != 1:
                    continue
                if (effect['modifyType'], change['modifyType']) != (2, 2) or effect['activeCondition']:
                    raise ValueError(f'未知费用调整 {key}')
                modifiers.add((tier['level'], round(change['paramValue'], 5)))
        if len(modifiers) > 1:
            raise ValueError(f'潜能修正冲突 {key}')
        record = dict(cost=amounts.pop(), element=characters[key]['charTypeId'])
        if modifiers:
            record['potential'], record['multiplier'] = modifiers.pop()
        records[key] = record
    # 男、女管理员共用费用；另有不区分形态的背包模板。
    base = records['chr_0003_endminf']
    if {r['costValue'] for r in patches['chr_0002_endminm_ultimate_skill']['SkillPatchDataBundle']} != {base['cost']}:
        raise ValueError('管理员形态费用不一致')
    for key in ('chr_0002_endminm', 'chr_9000_endmin'):
        records[key] = base
    if set(records) != set(characters):
        raise ValueError('缺少干员映射 ' + str(set(records) ^ set(characters)))
    return dict(table_version=read(tables / 'manifest.json')['latest'], operators=dict(sorted(records.items())))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('tables', type=Path)
    parser.add_argument('axis', type=Path)
    parser.add_argument('--effects', type=Path)
    parser.add_argument('--output', type=Path, default=RUNTIME / 'ultimate_rules.json')
    args = parser.parse_args()
    result = rules(args.tables, read(args.effects or args.tables / 'PotentialTalentEffectTable.json'), args.axis)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n', encoding='utf8', newline='\n')
    print('已交叉核对', result['table_version'], len(result['operators']), '个干员模板')
