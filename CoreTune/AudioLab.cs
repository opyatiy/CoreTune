using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Dsp;
using WebRtcVad.NET;
namespace CoreTune;

static class AudioSamples {
 public static float Read(byte[] b,int at,WaveFormat format){
    return format.BitsPerSample switch{
      16=>BitConverter.ToInt16(b,at)/32768f,
      24=>((b[at]<<8)|(b[at+1]<<16)|(b[at+2]<<24))/2147483648f,
      32 when format.Encoding==WaveFormatEncoding.Pcm=>BitConverter.ToInt32(b,at)/2147483648f,
      32=>BitConverter.ToSingle(b,at),
      _=>0f
    };
 }
}
sealed class Spectrum:IDisposable {
 const int Count=2048;
 readonly Complex[] fft=new Complex[Count];
 readonly float[] history=new float[Count];
 public volatile int[] Bars=new int[28];
 int cursor,since;
 public long EventTime;
 WasapiLoopbackCapture? capture;
 public volatile bool Failed;
 public void Start(MMDevice device){
   capture=new WasapiLoopbackCapture(device);
   capture.DataAvailable+=(_,e)=>{try{Read(e.Buffer,e.BytesRecorded,capture!.WaveFormat);}catch{Failed=true;}};
   capture.RecordingStopped+=(_,e)=>{if(e.Exception!=null)Failed=true;};capture.StartRecording();
 }
 public void Read(byte[] data,int length,WaveFormat format){
    int step=format.BlockAlign;
    for(int i=0;i+step<=length;i+=step){
       float a=AudioSamples.Read(data,i,format);
       float b=format.Channels>1?AudioSamples.Read(data,i+format.BitsPerSample/8,format):a;
       history[cursor]=(a+b)*.5f;cursor=(cursor+1)%Count;since++;
    }
    if(since<format.SampleRate/30)return;
    since=0;
    for(int j=0;j<Count;j++){fft[j].X=(float)(history[(j+cursor)%Count]*FastFourierTransform.HannWindow(j,Count));fft[j].Y=0;}
    FastFourierTransform.FFT(true,11,fft);
    int[] vals=new int[28];
    for(int i=0;i<vals.Length;i++){
       int lo=Math.Max(1,(int)(42*Math.Pow(360,i/28d)*Count/format.SampleRate));
       int hi=Math.Min(Count/2,Math.Max(lo+1,(int)(42*Math.Pow(360,(i+1)/28d)*Count/format.SampleRate)));
       double pow=0;
       for(int j=lo;j<hi;j++)pow=Math.Max(pow,fft[j].X*fft[j].X+fft[j].Y*fft[j].Y);
       double db=10*Math.Log10(pow+1e-14);
       vals[i]=(int)Math.Clamp((db+83+i*.4)*1.45,0,100);
    }
    Bars=vals;Interlocked.Exchange(ref EventTime,Environment.TickCount64);
 }
 public void Dispose(){try{capture?.StopRecording();capture?.Dispose();}catch{}capture=null;}
}

// A two-hundred-millisecond speech gate. No recognition, audio files or network calls.
sealed class SpeechGate:IDisposable {
 readonly WebRtcVad.NET.WebRtcVad vad=new(){SampleRate=SampleRate.Rate16kHz,FrameLength=FrameLength.Length20ms,OperatingMode=OperatingMode.Aggressive};
 readonly object guard=new();
 readonly short[] frame=new short[320];
 int n,phase,points,score;
 double sum;
 bool stopped;
 MMDevice? source;
 WasapiCapture? mic;
 public long LastSpeech;
 public volatile int Meter;
 public volatile bool Faulted;
 public string Name="";
 public void Start(string id){
   using var en=new MMDeviceEnumerator();
   source=string.IsNullOrEmpty(id)?en.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Multimedia):en.GetDevice(id);
   if(source.DataFlow!=DataFlow.Capture||source.State!=DeviceState.Active)throw new IOException();
   Name=source.FriendlyName;
   mic=new WasapiCapture(source,true,50);
   mic.DataAvailable+=(_,e)=>{try{Process(e.Buffer,e.BytesRecorded,mic!.WaveFormat);}catch{Faulted=true;}};
   mic.RecordingStopped+=(_,e)=>{if(e.Exception!=null)Faulted=true;};mic.StartRecording();
 }
 public void Process(byte[] data,int length,WaveFormat fmt){
   lock(guard){
    if(stopped)return;
    for(int i=0;i+fmt.BlockAlign<=length;i+=fmt.BlockAlign){
       sum+=AudioSamples.Read(data,i,fmt);points++;phase+=16000;
       if(phase<fmt.SampleRate)continue;
       phase-=fmt.SampleRate;
       frame[n++]=(short)(32767*Math.Clamp(sum/points,-1,1));sum=0;points=0;
       if(n<frame.Length)continue;
       n=0;double e=0;
       foreach(var v in frame)e+=(double)v*v;
       var rms=Math.Sqrt(e/320)/32768;
       Meter=(int)Math.Clamp((20*Math.Log10(rms+1e-7)+66)*1.8,0,100);
       bool voice=vad.HasSpeech(frame.AsSpan())&&rms>.003;
       score=Math.Clamp(score+(voice?1:-2),0,14);
       if(score>=10)Interlocked.Exchange(ref LastSpeech,Environment.TickCount64);
    }
   }
 }
 public void Dispose(){
   lock(guard){if(stopped)return;stopped=true;Array.Clear(frame);vad.Dispose();}
   try{mic?.StopRecording();mic?.Dispose();source?.Dispose();}catch{}
 }
}

// Output-only sounds, with a bounded peak and envelope. Search is hard-panned.
sealed class Synth(int mode,int rate):ISampleProvider {
 public WaveFormat WaveFormat{get;}=WaveFormat.CreateIeeeFloatWaveFormat(rate,2);
 readonly Random rng=new(12345);
 readonly double[] low=[0d,0d],brown=[0d,0d];
 long frame;
 public volatile int Level=14;
 public int Read(float[] buffer,int offset,int count){
    int done=0;
    for(int i=0;i<count/2;i++){
      double t=(double)frame++/rate;
      if(mode<0&&t>=8)break;
      for(int ch=0;ch<2;ch++){
        double v=0;
        if(mode<0){
          double u=t%.95;
          if((mode==-3||mode==-(ch+1))&&u<.55){
            double env=Math.Sin(Math.PI*u/.55);
            v=.17*env*env*Math.Min(1,t/1.5)*Math.Sin(2*Math.PI*(1150*u+650*u*u));
          }
        }else{
          double white=rng.NextDouble()*2-1;
          low[ch]=.82*low[ch]+.18*white;
          brown[ch]=.993*brown[ch]+.036*white;
          double tide=Math.Pow(.5+.5*Math.Sin(t*.64+ch*.35),2);
          v=mode switch{
            1=>.4*white+.6*low[ch],
            2=>brown[ch]*2,
            _=>(.24+tide*.76)*(1.2*low[ch]+brown[ch]+.12*white)
          };
          v=Math.Clamp(v,-1,1)*Level/220d*Math.Min(1,t/.5);
        }
        buffer[offset+done++]=(float)v;
      }
    }
    return done;
 }
}
sealed class SoundOut : IDisposable {
 WasapiOut? player;
 public Synth? Source;
 public bool Playing=>player?.PlaybackState==PlaybackState.Playing;
 public void Start(MMDevice device,int mode,int level){
   int rate=device.AudioClient.MixFormat.SampleRate;
   if(device.AudioClient.MixFormat.Channels!=2)throw new IOException();
   Source=new Synth(mode,rate){Level=level};
   player=new WasapiOut(device,AudioClientShareMode.Shared,true,65);
   player.Init(Source.ToWaveProvider());player.Play();
 }
 public void Dispose(){try{player?.Stop();player?.Dispose();}catch{}player=null;Source=null;}
}
