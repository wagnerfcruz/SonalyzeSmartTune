import os
import glob
import re

def parse_designer_file(filepath):
    with open(filepath, 'r', encoding='utf-8', errors='ignore') as f:
        content = f.read()
    controls = []
    instantiation_pattern = re.compile(r'\s*(\w+)\s*=\s*new\s+([\w\.]+)\(\);')
    for match in instantiation_pattern.finditer(content):
        name, full_type = match.groups()
        ctype = full_type.split('.')[-1]
        controls.append({'name': name, 'type': ctype, 'props': {}})
    prop_pattern = re.compile(r'\s*(?:this\.)?(\w+)\.(\w+)\s*=\s*(.+?);')
    for match in prop_pattern.finditer(content):
        name, prop, val = match.groups()
        for c in controls:
            if c['name'] == name:
                c['props'][prop] = val.strip()
    return controls

def generate_react_component(name, controls):
    imports = "import React from 'react';\n\n"
    comp = f"export function {name}() {{\n"
    render = '  return (\n    <div className="winforms-container">\n'
    for c in controls:
        ctype = c['type']
        cname = c['name']
        props = c['props']
        text = props.get('Text', '""').strip('"').replace('"', '')
        if ctype in ['CheckBox', 'ReleaseClickCheckBox', 'RadioButton', 'ReleaseClickRadioButton']:
            render += f'      <label>\n        <input type="checkbox" id="{cname}" /> {text}\n      </label>\n'
        elif ctype == 'Label':
            render += f'      <div style={{{{ marginTop: "10px", fontWeight: "bold" }}}}>{text}</div>\n'
        elif ctype in ['ComboBox', 'DarkComboBox']:
            render += f'      <select id="{cname}" className="dark-select">\n        <option>Option 1</option>\n      </select>\n'
        elif ctype in ['Button', 'ReleaseClickButton']:
            render += f'      <button id="{cname}" className="btn-secondary">{text}</button>\n'
        elif ctype in ['NumericUpDown', 'DarkNumericUpDown']:
            render += f'      <div style={{{{ display: "flex", justifyContent: "space-between" }}}}>\n'
            render += f'        <span>{text if text else cname}</span>\n'
            render += f'        <input type="number" id="{cname}" className="dark-input" style={{{{ width: "80px" }}}} />\n'
            render += f'      </div>\n'
        elif ctype in ['GroupBox', 'RoundedPanel']:
            render += f'      <fieldset>\n        <legend>{text}</legend>\n      </fieldset>\n'
    render += '    </div>\n  );\n}\n'
    return imports + comp + render

def main():
    winforms_dir = '/Users/wagnercruz/workspace/Resonalyze/source/Options'
    out_dir = '/Users/wagnercruz/workspace/Resonalyze.Tauri/frontend/src/components/generated'
    os.makedirs(out_dir, exist_ok=True)
    for filepath in glob.glob(os.path.join(winforms_dir, '*.Designer.cs')):
        comp_name = os.path.basename(filepath).replace('.Designer.cs', '')
        react_code = generate_react_component(comp_name, parse_designer_file(filepath))
        with open(os.path.join(out_dir, f"{comp_name}.tsx"), 'w', encoding='utf-8') as f:
            f.write(react_code)
if __name__ == '__main__': main()
