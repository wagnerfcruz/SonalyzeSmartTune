#!/usr/bin/env python3
"""Valida a rastreabilidade documental T28. Executar da raiz, sem dependências externas."""
import csv
import json
import os
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[2]
BASE = 'ec7c1e91157292f2d9cb712fe214406ed449cb0e'

def git(*args):
    return subprocess.check_output(['git', '-C', str(ROOT), *args], text=True).strip()

def verify():
    assert git('branch', '--show-current') == 'docs/t28-skill-tcc-coverage'
    assert git('merge-base', BASE, 'HEAD') == BASE
    tracked = set(git('ls-files').splitlines())
    base_paths = set(git('ls-tree', '-r', '--name-only', BASE).splitlines())
    paths = set()
    def check(raw, origin=ROOT):
        target = (origin / raw).resolve()
        rel = target.relative_to(ROOT).as_posix()
        assert target.is_file(), ('arquivo ausente', rel)
        assert rel in tracked, ('não consta em git ls-files', rel)
        if rel.startswith(('backend/', 'frontend/')):
            assert rel in base_paths, ('não existe no commit-base', rel)
        paths.add(rel)
        return target
    for file in ['docs/T28-SKILL-TCC-COVERAGE.md', 'docs/audit/t28-cobertura-skill-tcc.md', 'THIRD-PARTY-NOTICES.md']:
        text = (ROOT / file).read_text()
        for raw in re.findall(r'\]\(([^)]+)\)', text):
            if not re.match(r'^(https?://|#)', raw):
                check(raw.split('#')[0], (ROOT / file).parent)
    rows = list(csv.DictReader((ROOT / 'docs/audit/t28-cobertura-skill-tcc.csv').open()))
    manifest = json.loads((ROOT / 'docs/audit/t28-fontes.json').read_text())
    assert len(rows) == len(manifest) == 883
    assert len({(x['repositorio'], x['caminho']) for x in rows}) == 883
    assert {(x['repositorio'], x['revisao'], x['caminho'], x['modo_git']) for x in rows} == {
        (x['repositorio'], x['revisao'], x['caminho'], x['modo']) for x in manifest}
    assert sum(x['repositorio'] == 'skill' for x in rows) == 348
    procedures = [x for x in rows if x['camada'] == 'procedimento']
    assert len(procedures) == 110
    allowed = {'Coberto', 'Parcial — lacuna', 'Planejado (T29/T30)', 'Excluído com justificativa'}
    for row in rows:
        assert row['status'] in allowed
        for column in ('referencias_smarttune', 'testes_smarttune'):
            for raw in filter(None, row[column].split(';')):
                check(raw)
        if row['camada'] == 'procedimento':
            assert row['evidencia'] == 'Inferido por leitura'
            assert row['fluxo_operador'] and row['simbolos'] and row['testes_smarttune']
    execution = json.loads((ROOT / 'docs/audit/t28-execucao.json').read_text())
    assert execution['base_smarttune'] == BASE
    assert int(execution['counters']['passed']) == len(execution['results']) == 239
    assert all(x['outcome'] == 'Passed' for x in execution['results'])
    main = (ROOT / 'docs/T28-SKILL-TCC-COVERAGE.md').read_text()
    observed = [ln for ln in main.splitlines() if ln.startswith('| ') and '**Observado em execução (E1)**' in ln]
    assert len(observed) == 11
    for line in observed:
        match = re.search(r'\[([^\]]+Tests)\]\(([^)]+)\)\.`([^`]+)`', line)
        assert match, line
        cls, path, method = match.groups()
        content = check(path, ROOT / 'docs').read_text()
        assert method in content, ('método ausente', method)
        assert any(cls + '.' + method in x['testName'] for x in execution['results']), ('não executado', method)
    assert git('rev-parse', BASE + ':.kiro/specs/car-audio-alignment-wizard/tasks.md') == git(
        'hash-object', '.kiro/specs/car-audio-alignment-wizard/tasks.md')
    subprocess.run(['git', '-C', str(ROOT), 'diff', '--check'], check=True)
    subprocess.run(['git', '-C', str(ROOT), 'diff', '--cached', '--check'], check=True)
    return {'base_smarttune': BASE, 'entradas_fontes': len(rows), 'skill': 348, 'tcc': 535,
            'vinculos_procedurais_inferidos': len(procedures), 'matriz_observados': len(observed),
            'matriz_inferidos': 1, 'testes_aprovados': 239, 'caminhos_smarttune_verificados': len(paths),
            'caminhos': sorted(paths), 'diff_check': 'limpo', 'tasks_md': 'inalterado'}

if __name__ == '__main__':
    print(json.dumps(verify(), ensure_ascii=False, indent=2))
