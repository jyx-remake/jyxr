using Game.Application;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Battle;
using Game.Core.Engine;
// Run from the solution root via report.py. Arguments are start, exclusive end and shard stride.
var m=new JsonContentLoader().LoadModContent([new("jyxr-base","mods/jyxr-base",true)]);
var c=m.Repository;
string[] people=["郭靖","张无忌","乔峰","张三丰"];
string[] talents=["侠之大者","乾坤护体","威震群雄","太极气场"];
for(int seed=int.Parse(args[0]);seed<int.Parse(args[1]);seed+=int.Parse(args[2]))
for(int who=0;who<4;who++)
foreach(int bonus in new[]{0,1500})
for(int mode=0;mode<4;mode++){
 int side=1+seed%2;
 var r=new DeterministicRandomService(41000+seed/2);
 var gs=new GameState();
 var session=new GameSession(gs,c,config:m.Config,randomService:r);
 var units=new List<BattleUnit>();
 for(int team=1;team<=2;team++)
 for(int i=0;i<3;i++){
  var id=new[]{people[who],"平一指",who==0 && bonus>0?"乔峰":"令狐冲"}[i];
  var ch=CharacterMapper.CreateInitial($"{team}_{i}",c.GetCharacter(id),gs.EquipmentInstanceFactory);
  if(i==2)ch.RemoveTalent("威震群雄");
  if(i==0&&(team!=side||(mode&1)==0)){
    ch.RemoveTalent(talents[who]);
    if(who==0)ch.SpecialSkills.Clear();
  }
  if(i==1&&(team!=side||(mode&2)==0))ch.SpecialSkills.Clear();
  if(bonus>0)ch.AddBaseStat(StatType.MaxHp,bonus);
  ch.RebuildSnapshot();
  int x=i==0?3:2;
  units.Add(new BattleUnit(ch.Id,ch,team,new GridPosition(team==1?x:10-x,new[]{1,0,2}[i]),team==1?BattleFacing.Right:BattleFacing.Left){
   BattleStyle=i==0?ch.Definition.BattleStyle:c.GetBattleAiProfile(i==1?"辅助":"均衡")});
 }
 var state=new BattleState(new BattleGrid(11,4),units);
 var e=new BattleEngine(new BattleDamageCalculator(r),random:r,buffResolver:c.GetBuff,legendSkillsProvider:c.GetLegendSkillsFor,battleExperienceEligibilityResolver:_=>false);
var ai=new BasicEnemyBattleAgent(new BattleTurnCandidateGenerator(e),new BattleAiPolicyResolver(session.SkillMaxLevelPolicy.GetMaxLevel));
e.StartBattle(state);

 var home=units.Where(u=>u.Team==side).ToArray();var lead=home[0];

 int turn=0,heals=0,triggers=0,amount=0,hurt=0,attacks=0,aim=0;
 var events=new List<string>();
 while(turn<800&&BattleOutcomeEvaluator.Evaluate(state).Kind==BattleOutcomeKind.Ongoing){
  var a=e.AdvanceUntilNextAction(state).Value!;
if(BattleOutcomeEvaluator.Evaluate(state).Kind!=BattleOutcomeKind.Ongoing)break;
var p=ai.Decide(state,a.Id);
if(a.Position!=p.MoveDestination&&!e.MoveTo(state,a.Id,p.MoveDestination).Success)throw new Exception("move");

 var skill=p.MainAction.SkillId??"";
 var hp=home.Select(u=>u.Hp).ToArray();
 var result=p.MainAction.SkillId is {} s?e.CastSkill(state,a.Id,BattleSkillCatalog.CollectSelectableSkills(a).First(x=>x.Id==s),p.MainAction.TargetPosition!.Value):e.Rest(state,a.Id);
if(!result.Success)throw new Exception(a.Id+" "+p+" "+result.Failure);


 if(a.Team==side&&skill=="华佗再世")heals++;
 if(a.Team!=side&&skill!=""){
   attacks++;if(result.Value!.AffectedUnitIds.Contains(lead.Id))aim++;
   hurt+=Math.Max(0,hp[1]-home[1].Hp);
 }
 foreach(var evt in result.Messages.OfType<ProtectionEvent>()){
  triggers++;amount+=evt.Amount;
  events.Add($"{turn+1}:{evt.Kind}:{evt.WardId}:{evt.Amount}");
 }
 turn++;
 }
 var o=BattleOutcomeEvaluator.Evaluate(state);
 Console.WriteLine(string.Join(",",people[who],bonus,mode,seed,o.WinningTeam==side?"W":o.WinningTeam!=null?"L":o.Kind.ToString(),turn,heals,triggers,amount,hurt,attacks,aim,home[1].IsAlive?1:0,string.Join("|",events)));
}
