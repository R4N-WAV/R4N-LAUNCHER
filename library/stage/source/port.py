# portrait framing for the phone: the same scene and lens, subject in the upper two thirds, words below. (dx, dy) shift, zoom
PF=dict(anbu=(0,0,1),mq5=(0,0,1),neethi=(0,0,1),isai=(.02,-.02,1.12),thudi=(0,0,1),x=(0,0,1),cry=(0,0,1),ih1=(0,0,1),kural=(0,0,1),ninaivu=(.03,-.02,1.1),ringo=(.03,-.02,1.14),atelier=(0,0,1),sample=(0,0,1),gallery=(0,0,1),arai=(0,0,1))
c_=sc.camera.data;dx,dy,z=PF[K];c_.shift_x=dx;c_.shift_y=-.10+dy;c_.lens*=z
