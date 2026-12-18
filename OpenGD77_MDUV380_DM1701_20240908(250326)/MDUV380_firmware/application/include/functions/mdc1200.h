/*
 * mdc1200.h
 *
 *  Created on: Nov 8, 2024
 *      Author: luyy
 */

#ifndef INCLUDE_FUNCTIONS_MDC1200_H_
#define INCLUDE_FUNCTIONS_MDC1200_H_

#include <stdint.h>

#if !defined(PLATFORM_GD77S)

#define MDC1200_FEC_K   7        // R=1/2 K=7 convolutional coder

typedef enum
{
	MDC_TX_IDLE = 0,
	MDC_TX_IN_PROGRESS,
	MDC_TX_FINISHED,
	MDC_TX_TERMINATE,
	MDC_TX_WAIT_PTT_OFF
} mdcSendProgress_t;

enum mdc1200_op_code_e {
    MDC1200_OP_CODE_PTT_ID = 0x01,
    MDC1200_OP_CODE_POST_ID = 0x01,
    MDC1200_OP_CODE_REMOTE_MONITOR = 0x11,
    MDC1200_OP_CODE_STATUS_REQ = 0x22,
    MDC1200_OP_CODE_RADIO_ENABLE = 0x2B,
    MDC1200_OP_CODE_RADIO_DISABLE = 0x2B,
    MDC1200_OP_CODE_CALL_ALERT = 0x35,
    MDC1200_OP_CODE_STS_XX = 0x46,
    MDC1200_OP_CODE_MSG_XX = 0x47,
    MDC1200_OP_CODE_RADIO_CHECK = 0x63
};

typedef int mdc_s32;
typedef unsigned int mdc_u32_t;
typedef short mdc_s16_t;
typedef unsigned short mdc_u16_t;
typedef char mdc_s8_t;
typedef unsigned char mdc_u8_t;
typedef int mdc_int_t;

extern volatile mdcSendProgress_t mdcTxProgress;
extern volatile uint8_t mdcPageSticky;
extern volatile uint32_t mdcForceUnmuteUntil;
extern volatile uint8_t mdcCallActive;

void mdcBitStreamSender(void);
void Play_mdc_ptt_id(void);
void Play_Call_mdc(mdc_u8_t op);
void Read_voice_data();

#define CALL_ALERT 1
#define RADIO_CHECK 2
#define SELCALL 3

#endif // PLATFORM_GD77S
#endif /* INCLUDE_FUNCTIONS_MDC1200_H_ */
