"""Source prerequisites only. A pass here is not a native-engine test."""
from pathlib import Path
import hashlib
import re
import sys

SOURCE = Path(__file__).resolve().parents[2] / 'src'
KEYS = 'Reflect IronWall BloodBattle Unrivaled Decapitate Surprise Redirect Victory Demoralize LastPlan'.split()
NAMES = ('受击反弹兵损 限制单段兵损 兵力越少伤害越高 受击损兵提高攻军 普攻概率削减敌主将体力 '
         '战法概率追加半威力伤害 所受战法兵损转给其他敌军 己方击破敌军后增伤 部分兵损转为敌军士气损失 '
         '被击破时使周围敌军混乱').split()


def main():
    source = SOURCE / 'Modules/Roster/Rules/PersonalityEffectDefinitions.cs'
    raw = source.read_bytes()
    registry = raw.decode('utf-8-sig')
    print('registry SHA256', hashlib.sha256(raw).hexdigest())
    print('legacy entries', len(re.findall(r'new BuiltIn\(PersonalityEffectKey\.\w+, \d+,', registry)))
    failed = 0
    labels = re.findall(r'new BuiltIn\(PersonalityEffectKey\.(\w+),\s*null,\s*"([^"]+)"', registry)
    for key, name in zip(KEYS, NAMES, strict=True):
        present = [text for item, text in labels if item == key] == [name]
        print('TC-F01-012', key, name, 'OK' if present else 'FAIL')
        failed += not present
    print('ten requested names, failures', failed)
    return int(bool(failed))


if __name__ == '__main__':
    sys.exit(main())
