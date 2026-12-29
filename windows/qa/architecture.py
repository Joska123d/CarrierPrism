"""Verify the frozen adapter's source boundary without importing device libraries."""
from pathlib import Path
import ast
import builtins
import symtable
from graphlib import TopologicalSorter
from importlib.util import resolve_name

ROOT=Path(__file__).resolve().parents[1]
ENGINE=ROOT/'engine'


def module(path):
    base=ENGINE if path.parent==ENGINE else ENGINE/'lib'
    parts=path.relative_to(base).with_suffix('').parts
    return '.'.join(parts[:-1] if parts[-1]=='__init__' else parts)


def imports(tree,name,modules,packages):
    """Keep local module names, even in functions executed only after a download."""
    package=name if name in packages else name.rpartition('.')[0]
    roots={key.partition('.')[0] for key in modules}
    def edge(target):
        root=target.partition('.')[0]
        if root not in roots:
            yield root
            return
        if target not in modules:
            raise ValueError(f'Unresolved local dependency {name} -> {target}')
        parts=target.split('.')
        for size in range(1,len(parts)+1):
            part='.'.join(parts[:size])
            if part!=target and part not in packages:
                raise ValueError(f'Missing parent package {part} for {target}')
            if part!=name or part==target:
                yield part
    for node in ast.walk(tree):
        if isinstance(node,ast.Import):
            for entry in node.names:
                yield from edge(entry.name)
        elif isinstance(node,ast.ImportFrom):
            try:
                base=resolve_name('.'*node.level+(node.module or ''),package)
            except ImportError as exc:
                raise ValueError(f'Invalid relative import in {name} at {node.lineno}') from exc
            yield from edge(base)
            if base not in packages:continue
            for entry in node.names:
                child=f'{base}.{entry.name}'
                # Package imports may refer to a public re-export
                # of the package as well as a submodule.
                if child in modules or (entry.name!='*' and entry.name not in packages[base]):
                    yield from edge(child)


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
            todo.extend(edges[key]&edges.keys())
    if seen!=edges.keys():raise ValueError(f'Unreachable engine modules: {edges.keys()-seen}')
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
    packages={}
    for name,p in modules.items():
        if p.name=='__init__.py':
            table=symtable.symtable(p.read_text(encoding='utf-8-sig'),name,'exec')
            packages[name]={s.get_name() for s in table.get_symbols() if s.is_imported() or s.is_assigned()}
    edges={}
    for name,path in modules.items():
        source=path.read_text(encoding='utf-8-sig')
        tree=ast.parse(source,filename=name)
        compile(tree,name,'exec',dont_inherit=True)
        missing=missing_globals(source,name)
        if missing:
            raise ValueError(f'Unresolved global names in {name}: {sorted(missing)}')
        edges[name]=set(imports(tree,name,modules,packages))
    order=verify(edges,front)
    count=sum(len(deps&edges.keys()) for deps in edges.values())
    print('PASS',len(paths),'source modules,',count,'local edges. Worker dependency order:',', '.join(order))
    for sample in ({'lib':{'adapter_start'}},{'adapter_start':{'adapter_start'}},
                   {'extra':{'tkinter'}},{'isolated':set()}):
        try:verify(edges|sample,front)
        except ValueError:continue
        raise AssertionError('Architecture policy not enforced')
    names={'fixture','fixture.worker','fixture.sibling'}
    pkg={'fixture':{'exported'}}
    def local(s):
        return set(imports(ast.parse(s),'fixture.worker',names,pkg))
    assert local('from . import sibling, exported')=={'fixture','fixture.sibling'}
    for sample in ('def slow():\n from .missing import run','from . import missing',
                   'import fixture.bad','from fixture import missing','from .. import sibling'):
        try:local(sample)
        except ValueError:continue
        raise AssertionError('Missing local module accepted')


if __name__=='__main__':check()
