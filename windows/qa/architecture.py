"""Verify the frozen adapter's source boundary without importing device libraries."""
from pathlib import Path
import ast
import builtins
import symtable
from graphlib import TopologicalSorter

ROOT=Path(__file__).resolve().parents[1]
ENGINE=ROOT/'engine'


def module(path):
    base=ENGINE if path.parent==ENGINE else ENGINE/'lib'
    parts=path.relative_to(base).with_suffix('').parts
    return '.'.join(parts[:-1] if parts[-1]=='__init__' else parts)


def imports(tree):
    for node in ast.walk(tree):
        if isinstance(node,ast.Import):
            yield from (entry.name.split('.')[0] for entry in node.names)
        elif isinstance(node,ast.ImportFrom) and not node.level and node.module:
            yield node.module.split('.')[0]


def verify(edges,front):
    # The worker may import the libraries. The libraries never reach back
    # to the pipe, requests or application-level operations.
    for name,deps in edges.items():
        if name not in front and deps & front:
            raise ValueError(f'Back dependency in {name}: {deps & front}')
        for pkg in {'tkinter','_tkinter','PIL'} & deps:
            raise ValueError(f'Desktop module {pkg} in {name}')
    graph={name:edges[name]&front for name in front}
    order=list(TopologicalSorter(graph).static_order())
    seen=set()
    todo=['adapter_start']
    while todo:
        key=todo.pop()
        if key not in seen:
            seen.add(key)
            todo.extend(graph[key])
    if seen!=front:raise ValueError(f'Unreachable worker modules: {front-seen}')
    return order


def missing_globals(source,name):
    root=symtable.symtable(source,name,'exec')
    defined=set(dir(builtins)) | {'__file__','__cached__','__annotations__',
                                  '__conditional_annotations__','__path__'}
    defined.update(s.get_name() for s in root.get_symbols() if s.is_imported() or s.is_assigned())
    unresolved=set()
    stack=[root]
    while stack:
        scope=stack.pop()
        stack.extend(scope.get_children())
        unresolved.update(s.get_name() for s in scope.get_symbols()
                          if s.is_global() and s.is_referenced() and s.get_name() not in defined)
    return unresolved


def check():
    sample="def validate(models):\n return all(m in removed_mapping for m in models)"
    assert missing_globals(sample,'sample')=={'removed_mapping'}
    paths=sorted(ENGINE.rglob('*.py'))
    modules={module(p):p for p in paths}
    if not len(paths)==len(modules)==len(set(key.casefold() for key in modules)):
        raise ValueError('Ambiguous module names')
    front={k for k,p in modules.items() if p.parent==ENGINE}
    edges={}
    for name,path in modules.items():
        source=path.read_text(encoding='utf-8-sig')
        tree=ast.parse(source,filename=name)
        compile(tree,name,'exec',dont_inherit=True)
        missing=missing_globals(source,name)
        if missing:
            raise ValueError(f'Unresolved global names in {name}: {sorted(missing)}')
        edges[name]=set(imports(tree))
    order=verify(edges,front)
    print('PASS',len(paths),'source modules. Worker dependency order:',', '.join(order))
    for sample in ({'lib':{'cs_service'}},{'cs_service':{'cs_service'}},{'extra':{'tkinter'}}):
        try:verify(edges|sample,front)
        except ValueError:continue
        raise AssertionError('Architecture policy not enforced')


if __name__=='__main__':check()
