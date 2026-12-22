import csv, pathlib, json, subprocess, sys, collections, statistics, concurrent.futures
tool=pathlib.Path(__file__).parent.resolve()
root=tool.parents[1]/'artifacts'/'protection'
root.mkdir(exist_ok=True,parents=True)
if '--run' in sys.argv:
    subprocess.run(['dotnet','build',str(tool/'ProtectionLab.csproj'),'-c','Release'],check=True)
    def run(i):
        with (root/f'verified{i}.csv').open('w') as f:
            subprocess.run(['dotnet',str(tool/'bin/Release/net10.0/ProtectionLab.dll'),str(i),'200','10'],stdout=f,check=True)
    with concurrent.futures.ThreadPoolExecutor(10) as pool: list(pool.map(run,range(10)))
data=collections.defaultdict(list)
raw=[]
for i in range(10):
    for row in csv.reader((root/f'verified{i}.csv').open()):
        assert len(row)==14
        data[tuple(row[:3])].append(row)
        raw.append(row)
assert len(data)==32
def write(name,header,rows):
    with (root/name).open('w',encoding='utf-8-sig',newline='') as f:
        writer=csv.writer(f)
        writer.writerow(header.split())
        writer.writerows(rows)
write('battles.csv','人物 加血 模式 编号 结果 行动 治疗次数 承伤次数 结算值 医生净受伤 对方施招 覆盖本人 医生存活 行动序号与触发事件',raw)
summary=[]
labels=['对照','承伤','治疗','承伤＋治疗']
for (hero,hp,mode),rows in data.items():
    rows.sort(key=lambda r:int(r[3]))
    assert [int(r[3]) for r in rows]==list(range(200))
    def total(i):return sum(int(r[i]) for r in rows)
    summary.append([hero,int(hp),labels[int(mode)],sum(r[4]=='W' for r in rows)/2,total(12)/2,
                    total(5)/200,total(6)/200,total(7)/200,round(100*total(11)/max(total(10),1),1),sum(r[4]=='Ongoing' for r in rows)])
write('summary.csv','人物 加血 方案 胜率% 医生存活% 平均行动 平均治疗次数 平均承伤次数 敌方施招覆盖本人% 未结束',summary)
for r in summary: print(*r)
html="""<!doctype html><html lang=zh-CN><meta charset=utf-8><meta name=viewport content="width=device-width,initial-scale=1">
<title>论剑台 · 护卫与医者</title>
<style>body{margin:4vw auto;max-width:1100px;padding:0 16px;background:#f6f2e8;color:#193b36;font:16px/1.7 system-ui}h1,h2{font-family:serif}section{background:#fffdf8;padding:18px;margin:18px 0;border-radius:14px;overflow:auto}select{padding:7px;font:inherit}table{border-collapse:collapse;width:100%;white-space:nowrap;font-variant-numeric:tabular-nums}td,th{padding:7px 12px;text-align:right;border-bottom:1px solid #eae5dc}td:first-child,th:first-child{text-align:left}th{color:#526d62}b,a{color:#a34324}meter{width:8vw;accent-color:#368675}tr:hover{background:#eee9de}</style>
<small>JYXR　/　基础版　/　4 × 11　/　镜像三人战</small><h1>护卫与医者</h1>
6,400 场 · 每组 100 个种子，左右各一次　<a href=summary.csv>汇总表</a>　<a href=battles.csv>逐场数据</a>
<section>选择对照环境　<select id=hp><option value=0>人物原始生命</option><option value=1500>全员额外 1,500 生命</option></select>
<h2>加上承伤后，医生能多活几场？</h2>
<table><thead><tr><th>人物</th><th>对照胜率</th><th>仅承伤</th><th>仅治疗</th><th>两者兼有</th><th>有治疗时医生存活率</th></tr></thead><tbody id=overview></tbody></table>
<p id=note></p></section>
<section><h2>各组实战统计</h2><table><thead><tr><th>人物</th><th>方案</th><th>胜率</th><th>医生存活</th><th>行动</th><th>华佗</th><th>承伤</th><th>敌招覆盖</th><th>截止</th></tr></thead><tbody id=detail></tbody></table></section>
<p>两队均为受测人物、平一指和一名输出。对面始终关闭新增承伤和华佗再世，双方保留医仙被动。郭靖的承伤组同时开启被动与主动援护。使用中性规则、正式引擎、自动决策，关闭战斗成长。每场最多 800 次行动。所有率以全组为分母，敌招覆盖按敌方施招中包含受测者的比例计算。</p>
<p>行动、华佗和承伤为场均次数。承伤计实际挡刀、分摊、光环减伤和强嘲讽，软嘲讽只影响评分。逐场模式 0–3 依次为对照、承伤、治疗、承伤＋治疗。事件按行动序号、类型、关联单位、结算值排列，结算值按转移或减免量记录，未截断到剩余生命。</p>
<script>
const rows=DATA,el=id=>document.getElementById(id),tr=r=>'<tr>'+r.map(v=>'<td>'+v+'</td>').join('')+'</tr>';
function draw(){
let r=rows.filter(a=>a[1]==el('hp').value);
el('overview').innerHTML=[...new Set(r.map(a=>a[0]))].map(n=>{let l=r.filter(a=>a[0]==n);return tr([n,...l.map(a=>a[3]+'%'),l[2][4]+'% → <b>'+l[3][4]+'%</b>'])}).join('');
el('detail').innerHTML=r.map(a=>tr([a[0],a[2],'<meter max=100 value='+a[3]+'></meter> '+a[3]+'%',a[4]+'%',...a.slice(5,8).map(v=>v.toFixed(2)),a[8]+'%',a[9]])).join('');
el('note').textContent=+el('hp').value?'郭靖加血组的输出换成关闭威震群雄的乔峰，以避免低输出僵局。其余组为令狐冲。请在同一行比较。':'四组均由令狐冲负责输出。医生存活率从仅治疗组对比到承伤＋治疗组。'
}el('hp').onchange=draw;draw()
</script></html>"""
(root/'index.html').write_text(html.replace('DATA',json.dumps(summary,ensure_ascii=False)))
