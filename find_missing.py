import ast
import os
import sys

def get_ast_nodes(filepath):
    if not os.path.exists(filepath):
        return None
    with open(filepath, 'r', encoding='utf-8') as f:
        try:
            return ast.parse(f.read(), filename=filepath)
        except Exception as e:
            print(f"Error parsing {filepath}: {e}")
            return None

def extract_definitions(tree):
    if not tree:
        return set(), {}, set()
    
    functions = set()
    classes = {}  # classname -> set of method names
    globals_list = set()
    
    for node in tree.body:
        if isinstance(node, ast.FunctionDef):
            functions.add(node.name)
        elif isinstance(node, ast.ClassDef):
            methods = set()
            for subnode in node.body:
                if isinstance(subnode, ast.FunctionDef):
                    methods.add(subnode.name)
            classes[node.name] = methods
        elif isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name):
                    globals_list.add(target.id)
                elif isinstance(target, ast.Tuple) or isinstance(target, ast.List):
                    for elt in target.elts:
                        if isinstance(elt, ast.Name):
                            globals_list.add(elt.id)
    return functions, classes, globals_list

def main():
    orig_path = "The_One_Translator_V4 build 99.5.py"
    print(f"Using original file: {orig_path}")
    
    orig_tree = get_ast_nodes(orig_path)
    orig_funcs, orig_classes, orig_globals = extract_definitions(orig_tree)
    
    # Also parse TOTV4.py if it exists and is different
    tot_funcs, tot_classes, tot_globals = set(), {}, set()
    if os.path.exists("TOTV4.py") and "TOTV4.py" != orig_path:
        tot_tree = get_ast_nodes("TOTV4.py")
        tot_funcs, tot_classes, tot_globals = extract_definitions(tot_tree)
        # Combine them to make sure we don't miss anything from either
        all_funcs = orig_funcs.union(tot_funcs)
        all_classes = {**orig_classes, **tot_classes}
        for k, v in orig_classes.items():
            if k in tot_classes:
                all_classes[k] = v.union(tot_classes[k])
        all_globals = orig_globals.union(tot_globals)
    else:
        all_funcs = orig_funcs
        all_classes = orig_classes
        all_globals = orig_globals

    # Now parse all files in src/
    src_dir = "src"
    src_funcs = set()
    src_classes = {}
    src_globals = set()
    
    for filename in os.listdir(src_dir):
        if filename.endswith(".py") and filename != "__init__.py":
            filepath = os.path.join(src_dir, filename)
            tree = get_ast_nodes(filepath)
            if tree:
                f, c, g = extract_definitions(tree)
                src_funcs.update(f)
                for classname, methods in c.items():
                    if classname not in src_classes:
                        src_classes[classname] = set()
                    src_classes[classname].update(methods)
                src_globals.update(g)
                
    # Compare
    missing_funcs = all_funcs - src_funcs
    print("\n--- Missing Top-Level Functions ---")
    if missing_funcs:
        for f in sorted(missing_funcs):
            print(f"  - {f}")
    else:
        print("  None")
        
    print("\n--- Missing Classes ---")
    missing_classes = set(all_classes.keys()) - set(src_classes.keys())
    if missing_classes:
        for c in sorted(missing_classes):
            print(f"  - {c}")
    else:
        print("  None")
        
    print("\n--- Missing Methods inside Classes ---")
    has_missing_methods = False
    for cname, methods in all_classes.items():
        if cname in src_classes:
            missing_methods = methods - src_classes[cname]
            if missing_methods:
                has_missing_methods = True
                print(f"  Class {cname} is missing methods:")
                for m in sorted(missing_methods):
                    print(f"    - {m}")
    if not has_missing_methods:
        print("  None")
        
    print("\n--- Missing Global Variables (Potential State Variables) ---")
    missing_globals = all_globals - src_globals
    # Filter out imports/standard names
    missing_globals = {g for g in missing_globals if not g.startswith("_")}
    if missing_globals:
        for g in sorted(missing_globals):
            # check if it is in some standard list or not
            print(f"  - {g}")
    else:
        print("  None")

if __name__ == "__main__":
    main()
