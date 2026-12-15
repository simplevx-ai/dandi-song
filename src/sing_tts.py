# 단디 노래만들기 - 사람 같은 AI 가이드 목소리 (Qwen3-TTS, Apache-2.0, 이 PC 그래픽카드)
# 프로그램이 쇼츠메이커\qwen_env 파이썬으로 이 파일을 실행한다. 새 모델은 받지 않는다(이미 받은 것만, 없으면 멈춤).
# 입력 job.json:
#   {"mode": "tts", "speaker": "Sohee", "instruct": "...", "items": [{"text": "가사 한 줄", "out": "...wav"}]}
#   {"mode": "asr", "files": ["...wav"]}          # 받아쓰기로 확인
# 출력: job.json.out.json  /  진행은 "prog 3/16" 줄로 표준출력
import json, os, sys, time

SHORTS = os.environ.get('DANDI_QWEN_HOME') or os.path.join(os.path.expanduser('~'), 'Desktop', '클로드', '쇼츠메이커')
os.environ['HF_HOME'] = os.path.join(SHORTS, 'qwen_models')
os.environ['HF_HUB_OFFLINE'] = '1'          # 새로 내려받지 않음
os.environ['TRANSFORMERS_OFFLINE'] = '1'
MODEL = 'Qwen/Qwen3-TTS-12Hz-1.7B-CustomVoice'
NEED_GB = 4.0   # Qwen 1.7B(fp16) + 받아쓰기 small


def gpu_wait(torch, wait_sec=300):
    """FLUX 같은 다른 작업이 그래픽카드를 쓰는 중이면(남은 메모리 부족) 비워질 때까지 기다림(최대 5분).
    FLUX 처리기는 켜져 있는 동안 flux_queue.lock을 계속 잡고 있어서, 잠금 파일 대신 남은 메모리로 판단한다."""
    t0 = time.time()
    while True:
        free, _ = torch.cuda.mem_get_info()
        if free >= NEED_GB * 1024 ** 3:
            return True
        if time.time() - t0 > wait_sec:
            return False
        print(f'wait 그래픽카드를 다른 작업이 쓰는 중(남은 {free / 1024 ** 3:.1f}GB) - 기다리는 중', flush=True)
        time.sleep(10)


def to16k(y, sr):
    import numpy as np
    from scipy.signal import resample_poly
    from math import gcd
    g = gcd(int(sr), 16000)
    return resample_poly(np.asarray(y, dtype=np.float32), 16000 // g, int(sr) // g).astype(np.float32)


def asr_model(cuda):
    from faster_whisper import WhisperModel
    return WhisperModel('small', device='cuda' if cuda else 'cpu', compute_type='float16' if cuda else 'int8',
                        download_root=os.path.join(os.environ['HF_HOME'], 'whisper'))


def main(job_path):
    import numpy as np
    import soundfile as sf
    import torch
    job = json.load(open(job_path, encoding='utf-8'))
    out_path = job_path + '.out.json'
    cuda = torch.cuda.is_available()
    if not cuda:
        json.dump({'error': '그래픽카드(CUDA)를 못 찾았어요'}, open(out_path, 'w', encoding='utf-8'), ensure_ascii=False); return 3
    if not gpu_wait(torch):
        json.dump({'error': '그래픽카드를 다른 작업이 5분 넘게 쓰는 중이에요'}, open(out_path, 'w', encoding='utf-8'), ensure_ascii=False); return 4
    res = {'items': []}
    try:
        if job.get('mode') == 'asr':
            asr = asr_model(True)
            for f in job['files']:
                y, sr = sf.read(f, dtype='float32', always_2d=False)
                if y.ndim > 1: y = y.mean(axis=1)
                segs, _ = asr.transcribe(to16k(y, sr), language='ko', vad_filter=False, beam_size=5)
                res['items'].append({'file': f, 'text': ' '.join(s.text.strip() for s in segs)})
                print('prog', len(res['items']), len(job['files']), flush=True)
        else:
            from qwen_tts import Qwen3TTSModel
            print('load 목소리 모델 불러오는 중', flush=True)
            import glob
            snaps = sorted(glob.glob(os.path.join(os.environ['HF_HOME'], 'hub', 'models--' + MODEL.replace('/', '--'), 'snapshots', '*')))
            if not snaps:
                json.dump({'error': '목소리 모델이 이 PC에 없어요(쇼츠메이커\\qwen_models)'}, open(out_path, 'w', encoding='utf-8'), ensure_ascii=False); return 6
            tts = Qwen3TTSModel.from_pretrained(snaps[-1], device_map='cuda:0', dtype=torch.float16, attn_implementation='sdpa')
            asr = asr_model(True)
            n = len(job['items'])
            for i, it in enumerate(job['items']):
                torch.manual_seed(int(it.get('seed', 7)))
                wavs, sr = tts.generate_custom_voice(text=it['text'], language='Korean', speaker=job.get('speaker') or 'Sohee',
                                                     instruct=job.get('instruct') or None)
                y = np.asarray(wavs[0], dtype=np.float32)
                sf.write(it['out'], y, sr)
                segs, _ = asr.transcribe(to16k(y, sr), language='ko', word_timestamps=True, vad_filter=False)
                words = [[round(w.start, 3), round(w.end, 3), w.word.strip()] for s in segs for w in (s.words or [])]
                res['items'].append({'out': it['out'], 'sr': sr, 'words': words, 'heard': ' '.join(w[2] for w in words)})
                print('prog', i + 1, n, flush=True)
    finally:
        torch.cuda.empty_cache()
    json.dump(res, open(out_path, 'w', encoding='utf-8'), ensure_ascii=False)
    return 0


if __name__ == '__main__':
    try:
        sys.stdout.reconfigure(encoding='utf-8'); sys.stderr.reconfigure(encoding='utf-8')
    except Exception:
        pass
    sys.exit(main(sys.argv[1]))
