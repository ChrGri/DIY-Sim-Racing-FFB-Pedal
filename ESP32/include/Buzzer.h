#include <Arduino.h>
#include "Pitches.h"

#ifndef BUZZER_PIN_U8
#define BUZZER_PIN_U8 1
#endif

#ifdef USING_BUZZER

    #include <math.h>
    #include "driver/ledc.h"
    class SimpleBuzzer {
    private:
        int buzzer_pin;
        int channel;
        const ledc_mode_t   mode  = LEDC_LOW_SPEED_MODE;
        const ledc_timer_t  timer = LEDC_TIMER_0;
        const ledc_channel_t ch   = LEDC_CHANNEL_0;
        const ledc_timer_bit_t res = LEDC_TIMER_12_BIT; // 12-bit 
        const uint32_t duty_max = (1u << LEDC_TIMER_12_BIT) - 1;
        const uint32_t duty_50  = duty_max / 2;         // 50% 

        void noTone_buzzer()
        {
            ledcDetach(buzzer_pin);
            ledcWrite(buzzer_pin, 0); 
        }
        
        void tone_buzzer(uint16_t frequency, uint16_t duration, uint8_t volume)// should add notone_buzzer after that
        {
            if (frequency == 0) 
            {
                // 0hz stop the buzzer
                ledc_stop(mode, ch, 0);
                return;
            }
            
            // setup buzzer
            ledc_set_freq(mode, timer, frequency);
            float duty = ((float)duty_50*(float)volume/100.0f*0.3f);
            ledc_set_duty(mode, ch, (uint32_t)duty);
            ledc_update_duty(mode, ch);
            delay(duration);

            // stop buzzer
            ledc_stop(mode, ch, 0);
            
        }
    public:
        void single_beep_tone(int sound_Hz, int duration)
        {
            //tone(buzzer_pin, sound_Hz, duration);
            // to distinguish the notes, set a minimum time between them.
            // the note's duration + 30% seems to work well:
            //delay(duration);
            // stop the tone playing:
            //noTone(buzzer_pin);


            if (sound_Hz == 0) 
            {
                // 0hz stop the buzzer
                ledc_stop(mode, ch, 0);
                return;
            }

            // setup buzzer
            ledc_set_freq(mode, timer, sound_Hz);
            ledc_set_duty(mode, ch, duty_50);
            ledc_update_duty(mode, ch);
            delay(duration);

            // stop buzzer
            ledc_stop(mode, ch, 0);
        }
        void play_melody_tone(int* melody, int melody_size, float* noteDurations)
        {
            // iterate over the notes of the melody:
            for (int thisNote = 0; thisNote < melody_size; thisNote++) {
                // to calculate the note duration, take one second divided by the note type.
                //e.g. quarter note = 1000 / 4, eighth note = 1000/8, etc.
                float noteDuration = 800 / noteDurations[thisNote];
                //tone(buzzer_pin, melody[thisNote], noteDuration);

                // to distinguish the notes, set a minimum time between them.
                // the note's duration + 30% seems to work well:
                single_beep_tone(melody[thisNote], (int)noteDuration);
                float pauseBetweenNotes = noteDuration * 1.3f;
                delay(pauseBetweenNotes);
                // stop the tone playing:
                //noTone(buzzer_pin);
                //single_beep_tone(1, (int)20);
                //delay(pauseBetweenNotes);
            }
        }
        void initialized(int pin, int _channel)
        {
            buzzer_pin=pin;
            channel = _channel;
            //ledcSetup(channel, 6000, 8);
            //ledcAttachChannel(buzzer_pin,6000,12,channel);
            //ledcAttach(buzzer_pin, 6000, 12);


            // setup config
            ledc_timer_config_t tcfg = {};
            tcfg.speed_mode      = mode;
            tcfg.duty_resolution = res;
            tcfg.timer_num       = timer;
            tcfg.freq_hz         = 1000; 
            tcfg.clk_cfg         = LEDC_AUTO_CLK;
            ledc_timer_config(&tcfg);

            //  binding channel with GPIO
            ledc_channel_config_t ccfg = {};
            ccfg.gpio_num   = buzzer_pin;
            ccfg.speed_mode = mode;
            ccfg.channel    = ch;
            ccfg.intr_type  = LEDC_INTR_DISABLE;
            ccfg.timer_sel  = timer;
            ccfg.duty       = 0;  
            ccfg.hpoint     = 0;
            ledc_channel_config(&ccfg);
            ledc_fade_func_install(0);
        }



        void single_beep_ledc_fade(int sound_Hz, int duration, float cycle)
        {
            if (sound_Hz <= 0 || duration <= 0)
            {
                ledc_stop(mode, ch, 0);
                return;
            }

            const int step_ms = 10;
            const int steps = max(1, duration / step_ms);
            const float volume_max = 30.0f;
            ledc_set_freq(mode, timer, (uint32_t)sound_Hz);

            for (int i = 0; i < steps; i++)
            {
                float progress = (float)(i + 1) / (float)steps;
                float volume = volume_max * sinf(PI * cycle * progress);
                volume = constrain(volume, 0.0f, volume_max);
                float duty = (float)duty_50 * (volume / 100.0f) * 0.3f;
                ledc_set_duty(mode, ch, (uint32_t)duty);
                ledc_update_duty(mode, ch);
                delay(step_ms);
            }
            ledc_stop(mode, ch, 0);
        }

        // Smooth continuous-PWM tone with optional pitch glide and subtle vibrato
        // ("PS3 orchestra tuning" feel). Calls ledc_stop() only once at the end.
        void tuning_tone_fade(float start_Hz, float target_Hz, int duration_ms,
                              int glide_ms, float volume_max,
                              float attack_ms = 220.0f,
                              float release_ms = 850.0f,
                              float vibrato_depth_hz = 0.0f,
                              float vibrato_rate_hz = 5.0f)
        {
            if (target_Hz <= 0.0f || duration_ms <= 0)
            {
                ledc_stop(mode, ch, 0);
                return;
            }

            const int step_ms = 10;
            const int steps = max(1, duration_ms / step_ms);
            const float eff_attack_ms = constrain(attack_ms, 0.0f, (float)duration_ms * 0.65f);
            const float eff_release_ms = constrain(release_ms, 0.0f, (float)duration_ms - eff_attack_ms);
            const float sustain_start = (float)duration_ms - eff_release_ms;

            for (int i = 0; i < steps; i++)
            {
                float elapsed_ms = (float)(i * step_ms);

                // Pitch glide: smoothly bend from start_Hz to target_Hz over glide_ms
                float freq_Hz = target_Hz;
                if (glide_ms > 0 && elapsed_ms < (float)glide_ms)
                {
                    float t = elapsed_ms / (float)glide_ms;
                    // Smooth ease-out curve so it "locks in" naturally
                    float eased = 1.0f - (1.0f - t) * (1.0f - t);
                    freq_Hz = start_Hz + (target_Hz - start_Hz) * eased;
                }
                else if (vibrato_depth_hz > 0.0f)
                {
                    // Fade vibrato in gently after locking onto the pitch
                    float vib_elapsed_s = (elapsed_ms - (float)glide_ms) * 0.001f;
                    float vib_env = constrain(vib_elapsed_s / 0.4f, 0.0f, 1.0f);
                    freq_Hz += vibrato_depth_hz * vib_env * sinf(2.0f * PI * vibrato_rate_hz * vib_elapsed_s);
                }

                // Amplitude envelope: smooth S-curve swell -> steady sustain -> gentle fade-out
                float env = 1.0f;
                if (eff_attack_ms > 0.0f && elapsed_ms < eff_attack_ms)
                {
                    float a = elapsed_ms / eff_attack_ms;
                    env = 0.5f * (1.0f - cosf(PI * a));
                }
                else if (eff_release_ms > 0.0f && elapsed_ms > sustain_start)
                {
                    float r = (elapsed_ms - sustain_start) / eff_release_ms;
                    r = constrain(r, 0.0f, 1.0f);
                    env = cosf((PI * 0.5f) * r);
                }

                float volume = constrain(volume_max * env, 0.0f, volume_max);
                float duty = (float)duty_50 * (volume / 100.0f) * 0.3f;
                ledc_set_freq(mode, timer, (uint32_t)lroundf(freq_Hz));
                ledc_set_duty(mode, ch, (uint32_t)duty);
                ledc_update_duty(mode, ch);
                delay(step_ms);
            }
            ledc_stop(mode, ch, 0);
        }

        void InitializedSound(int PedalID)
        {
            // PS3-inspired orchestra tuning:
            //   Slow S-curve swell with subtle vibrato, pure-5th pitch glide,
            //   and a long decrescendo so Throttle's A4 melts smoothly into silence.
            // Just-intonation pure fifths relative to A4 (440 Hz):
            //   D4 = 440 * 2/3 ≈ 293.33 Hz (rounds to 293 Hz in integer LEDC freq)
            //   E5 = 440 * 3/2 = 660.0 Hz (exact pure 5th)
            const float a4_ref_hz = (float)NOTE_A4;
            const float d4_just_hz = a4_ref_hz * (2.0f / 3.0f);
            const float e5_just_hz = a4_ref_hz * 1.5f;

            switch (PedalID)
            {
                case PEDAL_ID_THROTTLE:
                    // Slow swell A4 -> full hold -> long smooth decrescendo (0 -> 3300 ms)
                    tuning_tone_fade(a4_ref_hz, a4_ref_hz, 3300, 0, 38.0f, 1300.0f, 1200.0f, 1.5f, 5.0f);
                break;
                case PEDAL_ID_BRAKE:
                    // Enters at 500 ms, glides flat -> D4, swells under A4, fades out gently (ends 2950 ms)
                    delay(500);
                    tuning_tone_fade(d4_just_hz - 6.0f, d4_just_hz, 2450, 750, 22.0f, 1100.0f, 1000.0f, 1.0f, 4.8f);
                break;
                case PEDAL_ID_CLUTCH:
                    // Optional 3rd voice: enters at 950 ms, glides sharp -> E5 (ends 2900 ms)
                    delay(950);
                    tuning_tone_fade(e5_just_hz + 8.0f, e5_just_hz, 1950, 600, 20.0f, 800.0f, 900.0f, 1.0f, 5.3f);
                break;
                default:
                    single_beep_tone(770, 100);
                break;
            }
        }
    };
#else
    class SimpleBuzzer
    {
        public:
            inline void initialized(int, int) {}
            inline void single_beep_tone(int, int) {}
            inline void play_melody_tone(int *, int, float *) {}
            inline void single_beep_ledc_fade(int, int, float) {}
            inline void InitializedSound(int) {}
    };
    int BuzzerPin = 1;
#endif
extern SimpleBuzzer Buzzer;