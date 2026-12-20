"""blender -b --factory-startup --python ArtSource/Blender/bake_operator_combat.py
Bake 60 Hz in-place actions on the production skeleton. Run Tools/Rig/Import operator combat in Unity.
"""
import bpy, json, math
from mathutils import Vector as V, Matrix as M, Quaternion as Q
from pathlib import Path

here = Path(__file__).resolve().parent
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.fps = 60
bpy.ops.import_scene.fbx(filepath=str(here.parents[1]/"Assets/Characters/ExoOperator/ExoOperator_Production.fbx"), use_anim=False)
rig = next(o for o in scene.objects if o.type == "ARMATURE")
assert not rig.animation_data and not any(b.constraints for b in rig.pose.bones)
ad = rig.animation_data_create()
bones = rig.pose.bones
# Author targets in engine metres. Map into Blender's Z-up armature.
B = M(((-1,0,0),(0,0,1),(0,-1,0)))
X,Y,Z = (V(a) for a in ((1,0,0),(0,1,0),(0,0,1)))
def rot(x=0,y=0,z=0):
    return Q(Y,math.radians(y)) @ Q(X,math.radians(x)) @ Q(Z,math.radians(z))
def basis(f,u):
    f=f.normalized()
    r=u.cross(f).normalized()
    return M((r,f.cross(r),f)).transposed().to_quaternion()
def rest(n):
    return B @ bones[n].bone.head_local
def pos(n):
    return B @ bones[n].matrix.translation
def put(n,q,translation=None):
    pb=bones[n]
    m=pb.bone.matrix_local.copy()
    m = (B.transposed() @ q.to_matrix() @ B).to_4x4() @ m
    m.translation = B.transposed() @ translation if translation is not None else pb.matrix.translation
    pb.matrix=m
    bpy.context.view_layer.update()
    if n not in names: names.append(n)
def limb(a,b,c,goal,hint,ref):
    root=pos(a)
    u,v=(rest(a)-rest(b)).length,(rest(b)-rest(c)).length
    d=max(abs(u-v)+.01,min((goal-root).length,(u+v)*.993))
    axis=(goal-root).normalized()
    pole=(hint-axis*hint.dot(axis)).normalized()
    x=(u*u+d*d-v*v)/(2*d)
    mid=axis*x+pole*math.sqrt(max(0,u*u-x*x))
    put(a,basis(mid,pole) @ basis(rest(b)-rest(a),ref).inverted())
    lo=basis(axis*d-mid,pole) @ basis(rest(c)-rest(b),ref).inverted()
    put(b,lo)
    return lo
# frame, pelvis height, lean, chest yaw, right wrist xyz, blade yaw/elevation, weight transfer.
ready=(0,.875,9,18, .34,1.13,.35, 22,61,0)
takes = {
 "BladeReady":[ready,(36,.887,7,21,.36,1.15,.35,24,64,.01),(72,*ready[1:])],
 "Opening":[ready,(8,.81,15,52,.56,1.35,.09,107,19,-.04),(13,.83,15,15,.57,1.31,.37,57,5,.03),(17,.84,16,-26,.18,1.29,.67,0,7,.12),(23,.79,20,-61,-.30,1.23,.44,-79,-6,.13),(32,.83,13,-15,.03,1.14,.46,-26,41,.05),(40,*ready[1:])],
 "ReturnCut":[ready,(10,.83,15,-50,-.22,1.51,.42,-67,56,-.02),(18,.80,17,-11,.15,1.29,.65,0,7,.11),(24,.77,20,35,.55,1.03,.41,72,-26,.1),(33,.82,12,30,.49,1.05,.31,54,26,.03),(41,*ready[1:])],
 "Overhead":[ready,(11,.78,19,31,.37,1.38,.3,26,53,-.05),(21,.92,-9,16,.26,1.98,.13,3,137,-.07),(26,.89,1,2,.17,1.84,.39,2,81,0),(31,.77,27,-18,.11,1.34,.72,0,7,.12),(37,.68,41,-25,.15,.76,.63,-6,-21,.13),(46,.76,28,-18,.18,.90,.52,-13,10,.08),(60,*ready[1:])],
 "Rush":[ready,(5,.78,23,36,.55,1.16,.20,92,22,0),(13,.81,25,-28,.19,1.24,.75,0,9,.18),(19,.77,28,-52,-.27,1.09,.55,-77,-9,.15),(33,*ready[1:])],
 "AirCut":[ready,(8,.90,-8,35,.45,1.78,.18,66,91,0),(16,.86,23,-15,.19,1.30,.69,0,3,.08),(23,.78,39,-41,-.13,.92,.58,-51,-33,.12),(38,*ready[1:])],
}
for name,period in [('Guard',72),('Stride',40),('Sprint',28),('Brace',54)]:
    takes[name]=[(0,), (period,)]
actions=[]
for name,keys in takes.items():
    action=bpy.data.actions.new(name)
    action.use_fake_user=True
    ad.action=action
    names=[]
    prev={}
    frames=[]
    for i in range(keys[-1][0]+1):
        scene.frame_set(i)
        phase=i*math.tau/keys[-1][0]
        wave=math.sin(phase)
        run=name in ('Stride','Sprint')
        blade=len(keys[0])>1
        brace=name=='Brace'
        if blade:
            k=next(k for k in range(1,len(keys)) if keys[k][0]>=i)
            a,b=keys[k-1:k+1]
            ratio=(i-a[0])/(b[0]-a[0])
            w=ratio*ratio*(3-2*ratio)
            height,lean,yaw,x,y,z,az,el,shift=[p+(q-p)*w for p,q in zip(a[1:],b[1:])]
        else:
            height=(.82 if brace else .864)+wave*.011
            lean=17 if brace else (21 if name=='Sprint' else 10)
            yaw=(21+wave*3 if not run else wave*(24 if name=='Sprint' else 14))
            shift=0
        root=V((-.00065*yaw,height,shift))
        hip=rot(lean*.36, yaw*(-.56 if run else .46),wave*2)
        chest=rot(lean,yaw,-.09*yaw)
        put("pelvis",hip,root)
        for idx in range(1,4):put("spine_0"+str(idx),hip.slerp(chest,idx/3))
        put("neck_01",chest.slerp(Q(),.56))
        put("head",rot(4,yaw*.1))
        for s,side in [('_l',-1),('_r',1)]:
            pitch=max(0, -yaw*side)*.26
            put("clavicle"+s,rot(0,-side*9,side*pitch) @ chest)
            if brace: wrist=V((side*.20,1.47+wave*.012,.476))
            elif blade and side==1:wrist=V((x,y,z))
            elif run:
                swing=wave*side*(.33 if name=='Sprint' else .22)
                wrist=V((side*.235,1.20+.28*swing+.12*abs(wave),.21+swing))
            else:wrist=V((side*.22,1.32+side*.056+wave*.015,.37-side*.055))
            lo=limb('upperarm'+s,'lowerarm'+s,'hand'+s,wrist,V((side*.72,-1,-.62)), -Z)
            if blade and side==1:
                # This is the existing canonical weapon frame, inverse of the hand mount.
                # The blade points along local Y with a -7.7 degree tilt from Contents.
                mount=rot(-el,az) @ rot(90) @ rot(7.7)
                put('hand_r',mount @ basis(X,Z).inverted())
            else:put("hand"+s,lo)
            toe=V((side*.209,.03,.32 if side<0 else -.115))
            foot=rot(0, -9 if side<0 else 29)
            ankle=toe+foot@(rest('foot'+s)-rest('ball'+s))
            limb('thigh'+s,'calf'+s,'foot'+s,ankle,V((side*.39,0,1)),Z)
            put('foot'+s,foot)
            put('ball'+s,foot)
        sample=[]
        for n in names:
            pb=bones[n]
            pb.rotation_mode='QUATERNION'
            q=pb.rotation_quaternion.copy()
            if n in prev: q.make_compatible(prev[n])
            pb.rotation_quaternion=q
            prev[n]=q.copy()
            pb.keyframe_insert("rotation_quaternion",frame=i,group=n)
            if n=="pelvis":pb.keyframe_insert("location",frame=i,group=n)
            delta=pb.matrix.to_quaternion() @ pb.bone.matrix_local.to_quaternion().inverted()
            q=(B@delta.to_matrix()@B.transposed()).to_quaternion()
            sample.extend((q.x,q.y,q.z,q.w))
        frames.extend((*pos('pelvis'),*sample))
    actions.append(dict(name=name,bones=names,data=[round(f,7) for f in frames]))
    print(name,action.frame_range,len(names),flush=True)
scene.frame_set(0)
scene.frame_start=0
scene.frame_end=72
(here/'Exports'/'OperatorCombat.json').write_text(json.dumps(dict(takes=actions),separators=(',',':')))
bpy.ops.wm.save_as_mainfile(filepath=str(here/'OperatorCombat.blend'),compress=True)
