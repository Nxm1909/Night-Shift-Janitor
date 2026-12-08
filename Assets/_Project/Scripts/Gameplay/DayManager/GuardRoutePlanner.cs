using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    // Short, scene-local detours around solid geometry and moving equipment. The authored
    // route still chooses the destination; capsule sweeps keep the detour out of obstacles.
    internal sealed class GuardRoutePlanner
    {
        private readonly CharacterController body;
        private readonly Transform player;
        private readonly List<Vector3> route = new();
        private int cursor;
        private float nextPlan;
        private Vector3 destination;
        public GuardRoutePlanner(CharacterController body, Transform player)
        { this.body = body; this.player = player; }

        public bool Next(Vector3 goal, out Vector3 point)
        {
            var start = body.transform.position;
            if ((goal-destination).sqrMagnitude>.01f ||
                (Time.time>=nextPlan && (cursor>=route.Count || !Clear(start,route[cursor],out _))))
            {
                destination=goal; nextPlan=Time.time+.5f; route.Clear();cursor=0;
                Plan(start,goal);
            }
            while(cursor<route.Count && Vector3.ProjectOnPlane(route[cursor]-start,Vector3.up).magnitude<.12f)cursor++;
            point=cursor<route.Count?route[cursor]:start;
            return cursor<route.Count;
        }

        private float Radius => body.radius*Mathf.Max(body.transform.lossyScale.x,body.transform.lossyScale.z)+.08f;
        private float Floor(Vector3 position) => position.y+(body.center.y-body.height*.5f)*body.transform.lossyScale.y;
        private bool Ignore(Collider c, float floor)
        {
            return !c || !c.enabled || c.isTrigger || c.transform.IsChildOf(body.transform) ||
                c.transform.IsChildOf(player) || c.bounds.max.y<=floor+body.stepOffset+.06f;
        }
        internal bool Clear(Vector3 from,Vector3 to,out Collider obstruction)
        {
            obstruction=null;
            Vector3 delta=Vector3.ProjectOnPlane(to-from,Vector3.up);
            if(delta.magnitude<.02f)return true;
            float floor=Floor(from), radius=Radius;
            float top=floor+body.height*body.transform.lossyScale.y;
            var bottomPoint=new Vector3(from.x,floor+body.stepOffset+radius+.08f,from.z);
            var topPoint=new Vector3(from.x,Mathf.Max(bottomPoint.y,top-radius-.04f),from.z);
            float nearest=float.PositiveInfinity;
            foreach(var hit in Physics.CapsuleCastAll(bottomPoint,topPoint,radius,delta.normalized,delta.magnitude,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            {
                if(Ignore(hit.collider,floor))continue;
                // A body already touching an obstacle must be allowed to step away.
                if(hit.distance<.05f)
                {
                    Vector3 away=Vector3.ProjectOnPlane(from-hit.collider.bounds.ClosestPoint(from),Vector3.up);
                    if(away.sqrMagnitude<.0001f)away=Vector3.ProjectOnPlane(from-hit.collider.bounds.center,Vector3.up);
                    if(Vector3.Dot(away,delta)>0f)continue;
                }
                if(hit.distance<nearest){nearest=hit.distance;obstruction=hit.collider;}
            }
            return !obstruction;
        }
        private void Plan(Vector3 start,Vector3 goal)
        {
            if(Clear(start,goal,out var blocker)){route.Add(goal);return;}
            Vector3 direction=Vector3.ProjectOnPlane(goal-start,Vector3.up).normalized;
            // Plan past the blocker, rather than ending inside the object being avoided.
            var bounds=blocker.bounds;
            float past=Vector3.Dot(bounds.center-start,direction)+
                Mathf.Abs(direction.x)*bounds.extents.x+Mathf.Abs(direction.z)*bounds.extents.z+Radius+1f;
            float distance=Mathf.Min(Vector3.ProjectOnPlane(goal-start,Vector3.up).magnitude,Mathf.Max(6f,past));
            Vector3 localGoal=start+direction*distance;
            var nodes=new List<Vector3>{start,localGoal};
            float floor=Floor(start);
            Vector3 center=(start+localGoal)*.5f;
            center.y=floor+body.height*body.transform.lossyScale.y*.5f;
            var extents=new Vector3(Mathf.Abs(localGoal.x-start.x)*.5f+4f,body.height*body.transform.lossyScale.y*.5f,
                Mathf.Abs(localGoal.z-start.z)*.5f+4f);
            var seen=new HashSet<Collider>();
            AddCorners(blocker);
            foreach(var c in Physics.OverlapBox(center,extents,Quaternion.identity,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                AddCorners(c);

            void AddCorners(Collider c)
            {
                if(nodes.Count>=98 || Ignore(c,floor) || !seen.Add(c))return;
                var b=c.bounds;b.Expand(new Vector3((Radius+.14f)*2f,0f,(Radius+.14f)*2f));
                foreach(float x in new[]{b.min.x,b.max.x}) foreach(float z in new[]{b.min.z,b.max.z})
                {
                    var corner=new Vector3(x,start.y,z);
                    if(Vector3.Distance(corner,center)>extents.magnitude+3f)continue;
                    // Do not route over an edge simply because it is clear of walls.
                    if(!Physics.Raycast(new Vector3(x,floor+body.stepOffset+.2f,z),Vector3.down,out var ground,
                        body.stepOffset+.65f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) || ground.normal.y<.65f)continue;
                    nodes.Add(corner);
                }
            }
            int count=nodes.Count;
            var cost=new float[count];var previous=new int[count];var visited=new bool[count];
            for(int i=0;i<count;i++){cost[i]=float.PositiveInfinity;previous[i]=-1;}cost[0]=0;
            for(int iteration=0;iteration<count;iteration++)
            {
                int current=-1;
                for(int i=0;i<count;i++)if(!visited[i]&&(current<0||cost[i]<cost[current]))current=i;
                if(current<0||float.IsPositiveInfinity(cost[current]))break;
                if(current==1)break;
                visited[current]=true;
                for(int i=1;i<count;i++)
                {
                    float candidate=cost[current]+Vector3.Distance(nodes[current],nodes[i]);
                    if(visited[i]||candidate>=cost[i]||!Clear(nodes[current],nodes[i],out _))continue;
                    cost[i]=candidate;previous[i]=current;
                }
            }
            if(previous[1]<0){PlanGrid(start,goal);return;}
            for(int i=1;i!=0;i=previous[i])route.Add(nodes[i]);
            route.Reverse();
        }

        // Fallback for long walls / carports where corner visibility alone has no route.
        // Eight neighbours per cell keep physics queries bounded instead of connecting every pair.
        private void PlanGrid(Vector3 start, Vector3 goal)
        {
            const float cell = .9f;
            const int budget = 5000;
            Vector2Int origin = Vector2Int.zero;
            var open = new List<Vector2Int>{origin};
            var costs = new Dictionary<Vector2Int,float>{{origin,0f}};
            var previous = new Dictionary<Vector2Int,Vector2Int>();
            var positions = new Dictionary<Vector2Int,Vector3>{{origin,start}};
            var closed = new HashSet<Vector2Int>();
            float limit = Vector3.Distance(start,goal) + 24f;
            for (int visited=0; open.Count>0 && visited<budget; visited++)
            {
                int best=0;
                float Score(Vector2Int key) => costs[key]+Vector3.Distance(positions[key],goal);
                for(int i=1;i<open.Count;i++)if(Score(open[i])<Score(open[best]))best=i;
                var current=open[best];open.RemoveAt(best);closed.Add(current);
                Vector3 at=positions[current];
                if(Clear(at,goal,out _))
                {
                    route.Add(goal);
                    for(var key=current;key!=origin;key=previous[key])route.Add(positions[key]);
                    route.Reverse();return;
                }
                for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++)
                {
                    if(x==0&&z==0)continue;
                    var key=current+new Vector2Int(x,z);
                    if(closed.Contains(key))continue;
                    var point=start+new Vector3(key.x*cell,0,key.y*cell);
                    if(Vector3.Distance(point,start)>limit)continue;
                    float floor=Floor(at);
                    if(!Physics.Raycast(new Vector3(point.x,floor+body.stepOffset+.2f,point.z),Vector3.down,
                        out var ground,body.stepOffset+.8f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)||ground.normal.y<.65f)continue;
                    point.y=ground.point.y-(body.center.y-body.height*.5f)*body.transform.lossyScale.y;
                    float cost=costs[current]+Vector3.Distance(at,point);
                    if(costs.TryGetValue(key,out float old)&&old<=cost||!Clear(at,point,out _))continue;
                    costs[key]=cost;positions[key]=point;previous[key]=current;
                    if(!open.Contains(key))open.Add(key);
                }
            }
        }
    }
}
