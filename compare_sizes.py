import ast, os

# Compare line counts of matching functions between original and src/
orig_funcs = {}
with open('The_One_Translator_V4 build 99.5.py', 'r', encoding='utf-8') as f:
    src = f.read()
tree = ast.parse(src)
for node in tree.body:
    if isinstance(node, (ast.FunctionDef, ast.ClassDef)):
        end_line = node.end_lineno if hasattr(node, 'end_lineno') else 0
        orig_funcs[node.name] = end_line - node.lineno + 1

# Parse src/ modules
src_dir = 'src'
src_funcs = {}
for fn in os.listdir(src_dir):
    if fn.endswith('.py') and fn != '__init__.py':
        fp = os.path.join(src_dir, fn)
        with open(fp, 'r', encoding='utf-8') as f:
            tree2 = ast.parse(f.read())
        for node in tree2.body:
            if isinstance(node, (ast.FunctionDef, ast.ClassDef)):
                end_line = node.end_lineno if hasattr(node, 'end_lineno') else 0
                src_funcs[node.name] = (fn, end_line - node.lineno + 1)

print('=== FUNCTION SIZE COMPARISON (original vs refactored) ===')
header = f"{'Function':<40} {'Orig':>8} {'Src':>8} {'File':<20} Status"
print(header)
print('-' * 90)
for name, orig_lines in sorted(orig_funcs.items(), key=lambda x: -x[1]):
    if name in src_funcs:
        src_file, src_lines = src_funcs[name]
        diff = src_lines - orig_lines
        status = 'OK' if abs(diff) < 10 else f'DIFF {diff:+d}'
        print(f"{name:<40} {orig_lines:>8} {src_lines:>8} {src_file:<20} {status}")
    else:
        print(f"{name:<40} {orig_lines:>8} {'MISSING':>8} {'???':<20} *** MISSING ***")
