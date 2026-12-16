# 단디 노래만들기 - AI 가수 가이드 (ACE-Step 1.5, MIT, 이 PC 그래픽카드)
# 프로그램이 노래모델\ACE-Step-1.5\.venv 파이썬으로 이 파일을 실행한다. 새 모델은 받지 않는다(이미 받은 것만).
# 입력 job.json:
#   {"lyrics": "[verse]\n가사…", "caption": "Korean ballad, female vocal…", "bpm": 72, "key": "C major",
#    "timesig": "4", "duration": 60, "seed": 42, "lm": "acestep-5Hz-lm-0.6B", "out": "...wav"}
# 출력: job.json.out.json  /  진행은 "load …", "step …", "wait …" 줄로 표준출력
#
# RTX 2070(Turing) 필수 설정 (12-16 시험으로 확인):
#  1. 노래 모델(DiT)은 bf16 강제 — fp16이면 숫자가 넘쳐 소리가 NaN(ACE-Step 이슈 #924)
#  2. 언어 모델(LM)은 bf16 그대로(dtype=None) — fp16이면 device-side assert 오류
#  3. 노래 만들기 직전에 LM을 내림 — 안 내리면 소리 풀기(VAE)가 CPU로 가서 45초 노래에 3시간
#  4. 빠르기·조·박자·길이·언어를 직접 주고 1단계(곡 정보 생각하기)는 건너뜀 — 90초 절약
import json, os, sys, time, shutil, functools

ROOT = os.environ.get('DANDI_ACE_HOME') or os.path.join(os.path.expanduser('~'), 'Desktop', '클로드', '노래모델', 'ACE-Step-1.5')
os.environ.setdefault('HF_HUB_OFFLINE', '1')        # 새로 내려받지 않음
os.environ.setdefault('TRANSFORMERS_OFFLINE', '1')
NEED_GB = 5.0


def say(*a):
    print(*a, flush=True)


def fail(out_path, msg, code):
    json.dump({'error': msg}, open(out_path, 'w', encoding='utf-8'), ensure_ascii=False)
    return code


def gpu_wait(torch, wait_sec=300):
    """다른 작업(FLUX·Qwen 등)이 그래픽카드를 쓰는 중이면 비워질 때까지 기다림(최대 5분)"""
    t0 = time.time()
    while True:
        free, _ = torch.cuda.mem_get_info()
        if free >= NEED_GB * 1024 ** 3:
            return True
        if time.time() - t0 > wait_sec:
            return False
        say(f'wait 그래픽카드를 다른 작업이 쓰는 중(남은 {free / 1024 ** 3:.1f}GB) - 기다리는 중')
        time.sleep(10)


def main(job_path):
    job = json.load(open(job_path, encoding='utf-8'))
    out_path = job_path + '.out.json'
    if not os.path.isdir(os.path.join(ROOT, 'checkpoints', 'acestep-v15-turbo')):
        return fail(out_path, 'AI 가수 모델이 이 PC에 없어요(노래모델\\ACE-Step-1.5\\checkpoints)', 6)
    sys.path.insert(0, ROOT)
    os.chdir(ROOT)
    import torch
    if not torch.cuda.is_available():
        return fail(out_path, '그래픽카드(CUDA)를 못 찾았어요', 3)
    if not gpu_wait(torch):
        return fail(out_path, '그래픽카드를 다른 작업이 5분 넘게 쓰는 중이에요', 4)

    import acestep.gpu_config as _g
    _g.cuda_supports_bfloat16 = lambda *a, **k: True
    import acestep.core.generation.handler.memory_utils as _mu
    _mu.cuda_supports_bfloat16 = lambda *a, **k: True
    from acestep.handler import AceStepHandler
    from acestep.llm_inference import LLMHandler
    from acestep.inference import GenerationParams, GenerationConfig, generate_music

    t_all = time.time()
    say('load AI 가수 모델 불러오는 중 (1/2)')
    dit = AceStepHandler()
    msg, ok = dit.initialize_service(project_root=ROOT, config_path='acestep-v15-turbo', device='auto', offload_to_cpu=True)
    if not ok:
        return fail(out_path, 'AI 가수 모델 불러오기 실패: ' + str(msg)[-200:], 5)
    say('load AI 가수 모델 불러오는 중 (2/2)')
    llm = LLMHandler()
    lm_name = job.get('lm') or 'acestep-5Hz-lm-0.6B'
    msg, lm_ok = llm.initialize(checkpoint_dir=os.path.join(ROOT, 'checkpoints'), lm_model_path=lm_name,
                                backend='pt', device='auto', offload_to_cpu=True, dtype=None)
    if not lm_ok:
        say('load 언어 모델 없이 진행(가사가 덜 또렷할 수 있음)')

    orig = dit.generate_music

    @functools.wraps(orig)   # inference.py가 인자 이름으로 걸러 넘기므로 이름표를 그대로 유지
    def gen(*a, **k):
        if llm.llm_initialized:
            llm.unload()
            torch.cuda.empty_cache()
        say('step 노래 부르는 중')
        return orig(*a, **k)
    dit.generate_music = gen

    say('step 가사 읽고 노래 설계하는 중')
    p = GenerationParams(task_type='text2music', thinking=bool(lm_ok),
                         caption=job.get('caption', ''), lyrics=job['lyrics'], vocal_language=job.get('lang', 'ko'),
                         bpm=int(job.get('bpm') or 80), keyscale=job.get('key', ''), timesignature=str(job.get('timesig', '4')),
                         duration=float(job.get('duration', 60)),
                         use_cot_metas=False, use_cot_caption=False, use_cot_language=False,
                         inference_steps=8, guidance_scale=1.0, seed=int(job.get('seed', 42)))
    save_dir = os.path.join(os.path.dirname(job['out']), 'ace_tmp_' + str(os.getpid()))
    t_gen = time.time()
    try:
        r = generate_music(dit, llm, params=p, config=GenerationConfig(batch_size=1, audio_format='wav'), save_dir=save_dir)
        if not r.success or not r.audios:
            return fail(out_path, 'AI 가수 노래 만들기 실패: ' + str(r.status_message)[-200:], 7)
        src = r.audios[0].get('path')
        shutil.move(src, job['out'])
    finally:
        shutil.rmtree(save_dir, ignore_errors=True)
        peak = torch.cuda.max_memory_allocated() / 1024 ** 3
        torch.cuda.empty_cache()
    res = {'out': job['out'], 'gen_sec': round(time.time() - t_gen, 1), 'total_sec': round(time.time() - t_all, 1),
           'peak_gb': round(peak, 2), 'lm': lm_name if lm_ok else ''}
    json.dump(res, open(out_path, 'w', encoding='utf-8'), ensure_ascii=False)
    say('done', res['total_sec'])
    return 0


if __name__ == '__main__':
    try:
        sys.stdout.reconfigure(encoding='utf-8'); sys.stderr.reconfigure(encoding='utf-8')
    except Exception:
        pass
    sys.exit(main(sys.argv[1]))
