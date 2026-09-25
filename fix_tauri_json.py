import json

with open('frontend/src-tauri/tauri.conf.json', 'r') as f:
    data = json.load(f)

if 'macOS' in data['tauri']['bundle']:
    del data['tauri']['bundle']['macOS']

with open('frontend/src-tauri/tauri.conf.json', 'w') as f:
    json.dump(data, f, indent=2)
