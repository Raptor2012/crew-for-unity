"""Time equivalent layouts in a disposable SpeedTrial scene. Python 3, Unity CLI and Node."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing, ExitStack
import json
from pathlib import Path
from statistics import median
import subprocess
import time
import uuid

def cli(args, project):
    r = subprocess.run(args, cwd=project, capture_output=True, text=True, timeout=90)
    if r.returncode:
        raise RuntimeError((r.stdout+r.stderr)[:600])
    return json.loads(r.stdout)

class Client:
    def __init__(self, args, project):
        self.proc = subprocess.Popen(args, cwd=project, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf8")
        self.seq = 0
        self.rpc("initialize",dict(protocolVersion="2025-06-18",capabilities={},clientInfo=dict(name="speed",version="1")))
        self.rpc("notifications/initialized",{},False)

    def rpc(self,method,params,reply=True):
        self.seq += 1
        msg = dict(jsonrpc="2.0",method=method,params=params)
        if reply:
            msg["id"] = self.seq
        self.proc.stdin.write(json.dumps(msg)+"\n")
        self.proc.stdin.flush()
        if reply:
            for line in self.proc.stdout:
                response = json.loads(line)
                if response.get("id") == self.seq:
                    if "error" in response:
                        raise RuntimeError(response["error"])
                    return response["result"]
            raise RuntimeError("MCP closed")

    def call(self,tool,**kwargs):
        reply = self.rpc("tools/call",dict(name=tool,arguments=kwargs))
        if reply.get("isError"):
            raise RuntimeError(str(reply)[:600])
        return reply["content"][0]["text"]

    def close(self):
        self.proc.stdin.close()
        self.proc.wait(timeout=10)

def code(root):
    return f'''var r=new GameObject("{root}").transform;
for(int i=0;i<48;i++){{var t=new GameObject("Slot"+i.ToString("D2")).transform;
t.SetParent(r,false);t.localPosition=new Vector3(i%8*2,0,i/8*3);}}
return r.childCount;'''

def verify(root):
    return f'''var s=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if(s.name!="SpeedTrial" || Application.isPlaying)return "wrong scene";
var roots=s.GetRootGameObjects().Where(o=>o.name=="{root}").ToArray();
bool ok=roots.Length==1;
foreach(var r in roots){{
ok &= r.activeSelf && r.GetComponents<Component>().Length==1 && r.transform.childCount==48 && r.transform.position==Vector3.zero && r.transform.rotation==Quaternion.identity && r.transform.localScale==Vector3.one;
for(int i=0;i<48;i++){{var t=r.transform.Find("Slot"+i.ToString("D2"));ok &= t!=null && t.GetSiblingIndex()==i && t.gameObject.activeSelf && t.GetComponents<Component>().Length==1 && t.localPosition==new Vector3(i%8*2,0,i/8*3)&&t.localRotation==Quaternion.identity&&t.localScale==Vector3.one&&t.childCount==0;}}
UnityEngine.Object.DestroyImmediate(r);}}
return ok?"verified-{root}":"invalid";'''

def run(project, rounds, clients):
    server = ["node",str(Path(__file__).resolve().parents[1]/"package"/"Server~"/"crew.mjs"),"--project",str(project)]
    unity = ["unity","command","script","eval"]
    info=cli(unity+['return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name+" "+Application.isPlaying+" "+Crew.State.AgentCount;',"--result-only"],project)
    if info.get("result") != "SpeedTrial False 0":
        raise RuntimeError("Open a disposable SpeedTrial scene in Edit Mode with no active agents first.")
    with ExitStack() as stack:
        def client(args):
            return stack.enter_context(closing(Client(args,project)))
        pipes = [client(["unity","mcp","--project-path",str(project),"--tools","script_eval"]) for _ in range(clients)]
        crews = [client(server) for _ in range(clients)]
        pool = stack.enter_context(ThreadPoolExecutor(max_workers=clients))

        def prepare(mode, index, root):
            pipe, crew = pipes[index], crews[index]
            args = dict(root=root,columns=8,rows=6,prefix="Slot",step=[2,0,0],rowStep=[0,0,3])
            body = code(root)
            if mode == "Unity CLI":
                return lambda: cli(unity+[body,"--result-only"],project)
            if mode == "Crew CLI":
                cmd = server+["layout","name=Builder"]+[f"{k}={json.dumps(v) if isinstance(v,list) else v}" for k,v in args.items()]
                return lambda: cli(cmd,project)
            if mode == "Unity MCP":
                return lambda: pipe.call("script_eval",code=body)
            if mode == "Crew MCP":
                return lambda: crew.call("layout",name="Builder",**args)
            if mode == "Crew run":
                return lambda: crew.call("run",name="Builder",doing="Grid",code=body)

            def discover():
                agent = json.loads(crew.call("join",name="Builder",task="Grid"))["agent"]
                result = json.loads(crew.call("run",agent=agent,code=body,doing="Grid"))
                return json.dumps(dict(result,agent=agent))
            return discover

        def sample(mode):
            roots = ["Perf"+uuid.uuid4().hex[:12] for _ in range(clients)]
            calls = [prepare(mode,i,root) for i,root in enumerate(roots)]
            start = time.perf_counter()
            if clients == 1:
                replies = [calls[0]()]
            else:
                replies = list(pool.map(lambda fn: fn(),calls))
            ms = (time.perf_counter()-start)*1000
            for i, (root,reply) in enumerate(zip(roots,replies)):
                result = json.loads(reply) if isinstance(reply,str) else reply
                if "agent" in result:
                    crews[i].call("leave",agent=result["agent"])
                validation = json.loads(pipes[0].call("script_eval",code=verify(root)))
                actual = result.get("result")
                if isinstance(actual,dict):
                    actual = actual.get("count")
                if str(actual)!="48" or not validation.get("success") or validation.get("result")!="verified-"+root:
                    raise RuntimeError(f"{mode}: {str(result)[:300]} {str(validation)[:400]}")
            return round(ms,1)

        modes = ["Unity CLI","Crew CLI","Unity MCP","Crew MCP"]
        if clients == 1:
            modes.extend(["Crew join + run","Crew run"])
        data={m:[] for m in modes}
        for i in range(rounds+1):
            for m in (modes if i%2==0 else modes[::-1]):
                ms=sample(m)
                if i: data[m].append(ms)
                print(i,m,ms,flush=True)
        print(json.dumps({k:dict(ms=v,median=median(v)) for k,v in data.items()}))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("project",type=Path)
    parser.add_argument("--rounds",type=int,default=6)
    parser.add_argument("--clients",type=int,choices=[1,4],default=1)
    args=parser.parse_args()
    if args.rounds < 1:
        parser.error("rounds must be positive")
    run(args.project.resolve(),args.rounds,args.clients)
