/*
 * mdc1200.c
 *
 *  Created on: Nov 8, 2024
 *  MDC1200 uses 1200/1800 Hz FSK tone frequencies 1200 bits/s
 */

#if !defined(PLATFORM_GD77S)

#include "main.h"
#include "functions/settings.h"
#include "user_interface/uiLocalisation.h"
#include "user_interface/uiUtilities.h"
#include "interfaces/clockManager.h"
#include "functions/rxPowerSaving.h"

#if defined(CPU_MK22FN512VLL12)
#include "fsl_ftm.h"
#else // CPU_MK22FN512VLL12
#if !defined(PLATFORM_MD9600)
#include "hardware/AT1846S.h"
#endif
#endif // CPU_MK22FN512VLL12
#include "functions/mdc1200.h"
#include "hardware/HR-C6000.h"
#include "functions/satellite.h"
#if defined(HAS_GPS)
#include "interfaces/gps.h"
#endif
#include "user_interface/menuSystem.h"
#include "usb/usb_com.h"
#include "interfaces/hr-c6000_spi.h"
#include "functions/mdc_decode.h"


static volatile int lenBytes = 0;
static volatile uint32_t lastTone;
static volatile int bytePos = 0;
static volatile int bitPos = 0;
static volatile uint8_t dataByte;


static uint8_t  packet[128] ;
static uint8_t  mdcout[128] ;
// 1 preamble cycle (7 bytes, 4x 0x00 + 3x 0xFF)
static const uint8_t mdc_preamble_cycle[7] = {0x00,0x00,0x00,0x00,0xff,0xff,0xff};
#define MDC_PAGE_PREAMBLE_CYCLES 4  // page / selcall / radio check keep 28 bytes (4 cycles)
const uint8_t mdc1200_sync[5] = {0x07, 0x09, 0x2a, 0x44, 0x6f};

static void mdcBuildPreamble(uint8_t *p, uint8_t cycles)
{
    for (uint16_t i = 0; i < ((uint16_t)cycles * sizeof(mdc_preamble_cycle)); i++)
    {
        p[i] = mdc_preamble_cycle[i % sizeof(mdc_preamble_cycle)];
    }
}

const uint8_t mdc1200_sync_suc_xor[5] = {0xfb, 0x72, 0x40, 0x99, 0xa7};

volatile mdcSendProgress_t mdcTxProgress= MDC_TX_IDLE; // used in the ISR

volatile uint8_t mdcAckReceived = 0;
volatile uint16_t mdcAckId = 0;
volatile uint8_t mdcListenActive = 0;
volatile uint8_t mdcPageSticky = 0;
volatile uint32_t mdcForceUnmuteUntil = 0;
volatile uint8_t mdcCallActive = 0;

#define MDC_CALL_ATTEMPTS       3
#define MDC_CALL_ACK_WINDOW_MS  1500U

static void mdcTxEnded(void)
{
#if defined(CPU_MK22FN512VLL12)
	trxSelectVoiceChannel(AT1846_VOICE_CHANNEL_MIC);
	disableAudioAmp(AUDIO_AMP_MODE_RF);
#else // CPU_MK22FN512VLL12
#if defined(PLATFORM_MD9600)
	trxDTMFoff(true);
	trxSelectVoiceChannel(AT1846_VOICE_CHANNEL_MIC);
#else // PLATFORM_MD9600
	AT1846sWriteTone1Reg(0);

	disableAudioAmp(AUDIO_AMP_MODE_RF);
	HAL_GPIO_WritePin(RX_AUDIO_MUX_GPIO_Port, RX_AUDIO_MUX_Pin, GPIO_PIN_SET);
	radioWriteReg2byte(0x44, 0x06, 0xCC); // set back to FM default

	trxSelectVoiceChannel(AT1846_VOICE_CHANNEL_MIC);
#endif // PLATFORM_MD9600
	HRC6000SetMic(true);
#endif // CPU_MK22FN512VLL12
}

static bool mdcSendPacket()
{

	//lenBytes = encoderData.packetBufferBitPosition / 8;
	bytePos = 0;
	bitPos = 0;
	lastTone = 0xFFFFFFFF;

	htim6.Instance = TIM6;
	htim6.Init.Prescaler =  1; //  1 gives 1200 baud
	htim6.Init.CounterMode = TIM_COUNTERMODE_UP;

#if defined(PLATFORM_MD9600)
	htim6.Init.Period = 15000;
#else // PLATFORM_MD9600
	htim6.Init.Period = 30000;
#endif // PLATFORM_MD9600

	htim6.Init.AutoReloadPreload = TIM_AUTORELOAD_PRELOAD_DISABLE;
	if (HAL_TIM_Base_Init(&htim6) != HAL_OK)
	{
		Error_Handler();
	}

	TIM_MasterConfigTypeDef sMasterConfig = { 0 };
	sMasterConfig.MasterOutputTrigger = TIM_TRGO_RESET;
	sMasterConfig.MasterSlaveMode = TIM_MASTERSLAVEMODE_DISABLE;
	if (HAL_TIMEx_MasterConfigSynchronization(&htim6, &sMasterConfig) != HAL_OK)
	{
		Error_Handler();
	}

	HRC6000SetMic(false);

#if defined(PLATFORM_MD9600)
	uint32_t lastTone = 1;
	trxSetTone1(lastTone);
#else // PLATFORM_MD9600
	uint32_t lastTone = 0;
	AT1846sWriteTone1Reg(lastTone);
	trxSelectVoiceChannel(AT1846_VOICE_CHANNEL_TONE2);

	/*int volume = getVolumeControl() + 30;

	if (volume >= 0)
	{
		radioWriteReg2byte(0x44, 0x06, volume);
		HAL_GPIO_WritePin(RX_AUDIO_MUX_GPIO_Port, RX_AUDIO_MUX_Pin, GPIO_PIN_RESET);
		enableAudioAmp(AUDIO_AMP_MODE_RF);
	}*/
#endif // PLATFORM_MD9600

	mdcTxProgress = MDC_TX_IN_PROGRESS;
	HAL_TIM_Base_Start_IT(&htim6);

	return true;
}


void mdcBitStreamSender(void)
{
	uint32_t newTone;

	if (mdcTxProgress != MDC_TX_IN_PROGRESS || aprsTxProgress == APRS_TX_IN_PROGRESS)
	{
		return;
	}

	if (bitPos % 8 == 0)
	{
		dataByte = mdcout[bytePos];
		bytePos++;

		if (bytePos == lenBytes)
		{
//			AT1846SWriteTone1Reg(0);
			// just stop the ISR and flag that the data has been sent.

#if defined(CPU_MK22FN512VLL12)
			FTM_StopTimer(FTM1);
			DisableIRQ(FTM1_IRQn);
#else // CPU_MK22FN512VLL12
			HAL_TIM_Base_Stop_IT(&htim6);
#endif // CPU_MK22FN512VLL12

			mdcTxProgress = MDC_TX_FINISHED;			// Tell the foreground we've finished, so it can do the speaker and other stuff
			return;
		}
	}

#if defined(CPU_MK22FN512VLL12)
	newTone = (encoderData.baudIs300 ? 16000 : 12000) + ((dataByte & 0x01) ? (encoderData.baudIs300 ? 2000 : 10000) : 0);

	if (newTone != lastTone)
	{
		AT1846sWriteTone1Reg(newTone);
	}
#else // CPU_MK22FN512VLL12
#if defined(PLATFORM_MD9600)
	newTone = 1200 + ((dataByte & 0x01) ? 1000 : 0);
	if (newTone != lastTone)
	{
		int tval = (newTone * 65536) / 32000;												//calculate the value required to generate this tone
		uint8_t tH = (tval >> 8) & 0xFF;
		uint8_t tL = tval & 0xFF;
		SPI0WritePageRegByteExtended(0x01, 0x11B, tH);// Set  DTMF tone osc 1 to frequency of the required tone
		SPI0WritePageRegByteExtended(0x01, 0x11A, tL);


		SPI0WritePageRegByteExtended(0x01, 0x123, tH);// Set  DTMF tone osc 2 to frequency of the required tone
		SPI0WritePageRegByteExtended(0x01, 0x122, tL);
		lastTone = newTone;
	}
#else // PLATFORM_MD9600
	newTone = (12000) + ((dataByte & 0x80) ? 0 : 6000);  //1200Hz or 1800Hz ?
	if (newTone != lastTone)
	{
		AT1846sWriteTone1Reg(newTone);
		lastTone = newTone;
	}
#endif // PLATFORM_MD9600
#endif // CPU_MK22FN512VLL12

	dataByte <<= 1;
	bitPos++;
}


uint16_t compute_crc( void *data, unsigned int data_len) {    // let the CPU's hardware do some work :)
// using the reverse computation and polynominal avoids having to reverse the bit order during and after
			unsigned int   i;
			const uint8_t *data8 = (const uint8_t *)data;
			uint16_t       crc = 0;
			for (i = 0; i < data_len; i++)
			{
				unsigned int k;
				crc ^= data8[i];
				for (k = 8; k > 0; k--)
					crc = (crc & 1u) ? (crc >> 1) ^ 0x8408 : crc >> 1;
			}
			return crc ^ 0xffff;
}

uint16_t extractHex(const char *str) {
    uint16_t result = 0;
    while (*str) {
        char c = *str++;
        if (c >= '0' && c <= '9')
        {
            result = (result << 4) | (c - '0');
        }
        else if (c >= 'A' && c <= 'F')
        {
            result = (result << 4) | (c - 'A' + 10);
        }
        else if (c >= 'a' && c <= 'f')
        {
           result = (result << 4) | (c - 'a' + 10);
        }
        else
        {
            continue; // 閬囧埌闈炲崄鍏繘鍒跺瓧绗︼紝鍋滄瑙ｆ瀽
        }
    }
    return result;
}


/////////////////////////////////////////////////////

// **********************************************************
// TX

void xor_modulation(void *data, const unsigned int size) {    // exclusive-or succesive bits - the entire packet
    unsigned int i;
    uint8_t *data8 = (uint8_t *) data;
    uint8_t prev_bit = 0;
    for (i = 0; i < size; i++) {
        int bit_num;
        uint8_t in = data8[i];
        uint8_t out = 0;
        for (bit_num = 7; bit_num >= 0; bit_num--) {
            const uint8_t new_bit = (in >> bit_num) & 1u;
            if (new_bit != prev_bit)
                out |= 1u << bit_num;        // previous bit and new bit are different - send a '1'
            prev_bit = new_bit;
        }
        data8[i] = out ^ 0xff;
    }
}

uint8_t *encode_data(void *data) {
    // R=1/2 K=7 convolutional coder
    //
    // OP  ARG  ID    CRC   STATUS  FEC bits
    // 01  80   1234  2E3E  00      6580A862DD8808
    //
    // 1. reverse the bit order for each byte of the first 7 bytes (to undo the reversal performed for display, above)
    // 2. feed those bits into a shift register which is preloaded with all zeros
    // 3. for each bit, calculate the modulo-2 sum: bit(n-0) + bit(n-2) + bit(n-5) + bit(n-6)
    // 4. then for each byte of resulting output, again reverse those bits to generate the values shown above

    uint8_t *data8 = (uint8_t *) data;
 //   uint8_t *data1 = (uint8_t *) data;
 //  USB_DEBUG_printf("mdcin: %x %x %x %x %x %x %x %x %x %x ", data1[0],data1[1],data1[2],data1[3],data1[4],data1[5],data1[6],data1[7],data1[8],data1[9]);

    {    // add the FEC bits to the end of the data
        unsigned int i;
        uint8_t shift_reg = 0;
        for (i = 0; i < MDC1200_FEC_K; i++) {
            unsigned int bit_num;
            const uint8_t bi = data8[i];
            uint8_t bo = 0;
            for (bit_num = 0; bit_num < 8; bit_num++) {
                shift_reg = (shift_reg << 1) | ((bi >> bit_num) & 1u);
                bo |= (((shift_reg >> 6) ^ (shift_reg >> 5) ^ (shift_reg >> 2) ^ (shift_reg >> 0)) & 1u) << bit_num;
            }
            data8[MDC1200_FEC_K + i] = bo;
        }
    }
  //  USB_DEBUG_printf("fecout: %x %x %x %x %x %x %x %x %x %x ", data8[7],data8[8],data8[9],data8[10],data8[11],data8[12],data8[13],data8[14],data8[15],data8[16]);

    {    // interleave the bits

        unsigned int i;
        unsigned int k;
        uint8_t interleaved[(MDC1200_FEC_K * 2) * 8];   // temp individual bit storage

        // interleave order
        //  0, 16, 32, 48, 64, 80,  96,
        //  1, 17, 33, 49, 65, 81,  97,
        //  2, 18, 34, 50, 66, 82,  98,
        //  3, 19, 35, 51, 67, 83,  99,
        //  4, 20, 36, 52, 68, 84, 100,
        //  5, 21, 37, 53, 69, 85, 101,
        //  6, 22, 38, 54, 70, 86, 102,
        //  7, 23, 39, 55, 71, 87, 103,
        //  8, 24, 40, 56, 72, 88, 104,
        //  9, 25, 41, 57, 73, 89, 105,
        // 10, 26, 42, 58, 74, 90, 106,
        // 11, 27, 43, 59, 75, 91, 107,
        // 12, 28, 44, 60, 76, 92, 108,
        // 13, 29, 45, 61, 77, 93, 109,
        // 14, 30, 46, 62, 78, 94, 110,
        // 15, 31, 47, 63, 79, 95, 111

        // bit interleaver
        for (i = 0, k = 0; i < (MDC1200_FEC_K * 2); i++) {
            unsigned int bit_num;
            const uint8_t b = data8[i];
            for (bit_num = 0; bit_num < 8; bit_num++) {
                interleaved[k] = (b >> bit_num) & 1u;
                k += 16;
                if (k >= sizeof(interleaved))
                    k -= sizeof(interleaved) - 1;
            }
        }

        // copy the interleaved bits back to the data buffer
        for (i = 0, k = 0; i < (MDC1200_FEC_K * 2); i++) {
            int bit_num;
            uint8_t b = 0;
            for (bit_num = 7; bit_num >= 0; bit_num--)
                if (interleaved[k++])
                    b |= 1u << bit_num;
            data8[i] = b;
        }
    }

    //USB_DEBUG_printf("mdcout: %x %x %x %x %x %x %x %x %x %x ", data8[7],data8[8],data8[9],data8[10],data8[11],data8[12],data8[13],data8[14],data8[15],data8[16]);
    return data8 + (MDC1200_FEC_K * 2);
}

unsigned int MDC1200_encode_single_packet(void *data, const uint8_t op, const uint8_t arg, const uint16_t unit_id, const uint8_t preambleCycles) {
    unsigned int size;
    uint16_t crc;
    uint8_t *p = (uint8_t *) data;
    const uint8_t preambleLen = (uint8_t)(preambleCycles * sizeof(mdc_preamble_cycle));

    mdcBuildPreamble(p, preambleCycles);
    p += preambleLen;
    memcpy(p, mdc1200_sync, sizeof(mdc1200_sync));
    p += sizeof(mdc1200_sync);

    p[0] = op;
    p[1] = arg;
    p[2] = (unit_id >> 8) & 0x00ff;
    p[3] = (unit_id >> 0) & 0x00ff;
    crc = compute_crc(p, 4);
    p[4] = (crc >> 0) & 0x00ff;
    p[5] = (crc >> 8) & 0x00ff;
    p[6] = 0;      // unknown field (00 for PTTIDs, 76 for STS and MSG)

    //USB_DEBUG_printf("crc:%x %x\n", p[4],p[5]); // debug display crc
    //USB_DEBUG_printf("mdc: %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x", packet[0],packet[1],packet[2],packet[3],packet[4],packet[5],packet[6],packet[7],packet[8],packet[9],packet[10],packet[11],packet[12],packet[13],packet[14],packet[15],packet[16],packet[17],packet[18],packet[19],packet[20],packet[21],packet[22],packet[23],packet[24],packet[25]); // debug display mdc
   // USB_DEBUG_printf("mdc: %x %x %x %x %x %x %x %x %x %x ", p[0],p[1],p[2],p[3],p[4],p[5],p[6],p[7],p[8],p[9]);
    p = encode_data(p);
    //USB_DEBUG_printf("mdc: %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x", packet[0],packet[1],packet[2],packet[3],packet[4],packet[5],packet[6],packet[7],packet[8],packet[9],packet[10],packet[11],packet[12],packet[13],packet[14],packet[15],packet[16],packet[17],packet[18],packet[19],packet[20],packet[21],packet[22],packet[23],packet[24],packet[25]); // debug display mdc
    //USB_DEBUG_printf("mdc: %x %x %x %x %x %x %x %x %x %x ", p[0],p[1],p[2],p[3],p[4],p[5],p[6],p[7],p[8],p[9]);

    size = (unsigned int) (p - (uint8_t *) data);

    xor_modulation((uint8_t *)data+preambleLen, size-preambleLen);

    return size;
}

unsigned int MDC1200_encode_double_packet(void *data, const uint8_t op, const uint8_t arg, const uint16_t unit_id1, const uint8_t arg1, const uint8_t arg2, const uint16_t unit_id)
{
	unsigned int size;
	uint16_t     crc;
	uint8_t     *p = (uint8_t *)data;

	mdcBuildPreamble(p, MDC_PAGE_PREAMBLE_CYCLES);
	p += MDC_PAGE_PREAMBLE_CYCLES * sizeof(mdc_preamble_cycle);
	memcpy(p, mdc1200_sync, sizeof(mdc1200_sync));
	p += sizeof(mdc1200_sync);

	p[0] = op;
	p[1] = arg;
	p[2] = (unit_id1 >> 8) & 0x00ff;
	p[3] = (unit_id1 >> 0) & 0x00ff;
	crc = compute_crc(p, 4);
	p[4] = (crc >> 0) & 0x00ff;
	p[5] = (crc >> 8) & 0x00ff;
	p[6] = 0;      // status byte

	p = encode_data(p);

	p[0] = arg1;
	p[1] = arg2;
	p[2] = (unit_id >> 8) & 0x00ff;
	p[3] = (unit_id >> 0) & 0x00ff;
	crc = compute_crc(p, 4);
	p[4] = (crc >> 0) & 0x00ff;
	p[5] = (crc >> 8) & 0x00ff;
	p[6] = 0;      // status byte

	p = encode_data(p);

	size = (unsigned int)(p - (uint8_t *)data);

	//xor_modulation(data, size);
	xor_modulation(data + (MDC_PAGE_PREAMBLE_CYCLES * sizeof(mdc_preamble_cycle)), size - (MDC_PAGE_PREAMBLE_CYCLES * sizeof(mdc_preamble_cycle)));

	return size;
}

void TX_send_MDC1200(const uint8_t op, const uint8_t arg, const uint16_t id, const uint8_t preambleCycles)
    {
          //uint8_t  packet[42];
			uint8_t *p = (uint8_t *) mdcout;

          // create the MDC1200 packet
			memset(p,0,sizeof(mdcout));
           const unsigned int size = MDC1200_encode_single_packet(packet, op, arg, id, preambleCycles);
           //memcpy(p, mdc1200_pre, sizeof(mdc1200_pre));
           //p += sizeof(mdc1200_pre);
           memcpy(p, packet, size);
           //mdcout[size]=0x1f;

           //const uint8_t *p = (const uint8_t *)packet;
           lenBytes = (size / sizeof(mdcout[0]));//+2;
           //USB_DEBUG_printf("size: %d\n", lenBytes);
          // USB_DEBUG_printf("mdc: %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x\n", mdcout[0],mdcout[1],mdcout[2],mdcout[3],mdcout[4],mdcout[5],mdcout[6],mdcout[7],mdcout[8],mdcout[9],mdcout[10],mdcout[11],mdcout[12],mdcout[13],mdcout[14],mdcout[15],mdcout[16],mdcout[17],mdcout[18],mdcout[19],mdcout[20],mdcout[21],mdcout[22],mdcout[23],mdcout[24],mdcout[25],mdcout[26],mdcout[27],mdcout[28],mdcout[29],mdcout[30],mdcout[31],mdcout[32]); // debug display mdc

           mdcSendPacket();
    }

void TX_send_MDC1200_2B(const uint8_t op, const uint8_t arg, const uint16_t id1, const uint8_t arg1, const uint8_t arg2 ,const uint16_t id)
    {
 			uint8_t *p = (uint8_t *) mdcout;

          // create the MDC1200 packet
			memset(p,0,sizeof(mdcout));
           const unsigned int size = MDC1200_encode_double_packet(packet, op, arg, id1, arg1, arg2, id);
           memcpy(p, packet, size);
           //mdcout[size]=0x1f;

           lenBytes = (size / sizeof(mdcout[0]));//+2;
           //USB_DEBUG_printf("size: %d\n", lenBytes);
          // USB_DEBUG_printf("mdc: %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x %x\n", mdcout[0],mdcout[1],mdcout[2],mdcout[3],mdcout[4],mdcout[5],mdcout[6],mdcout[7],mdcout[8],mdcout[9],mdcout[10],mdcout[11],mdcout[12],mdcout[13],mdcout[14],mdcout[15],mdcout[16],mdcout[17],mdcout[18],mdcout[19],mdcout[20],mdcout[21],mdcout[22],mdcout[23],mdcout[24],mdcout[25],mdcout[26],mdcout[27],mdcout[28],mdcout[29],mdcout[30],mdcout[31],mdcout[32]); // debug display mdc
           mdcSendPacket();
    }

void Play_mdc_ptt_id(void)
{
	uint8_t cycles = 1;
	uint8_t stored = nonVolatileSettings.MDC_PREAMBLE & 0x0F;
	if ((stored >= 1) && (stored <= (MDC_PREAMBLE_MAX_CYCLES + 1)))
	{
		cycles = stored - 1;
	}
	TX_send_MDC1200(MDC1200_OP_CODE_POST_ID, 0x00, nonVolatileSettings.MDC_ID, cycles);
	while(mdcTxProgress == MDC_TX_IN_PROGRESS)
	{};
	mdcTxEnded();
}

void Play_Call_mdc(uint8_t op)
{
	char call_id[4] ;
	char linebuf[24];

	if (uiDataGlobal.DTMFContactList.buffer[0] != 0xFFU)
	{

#if defined(HAS_GPS)
					if (nonVolatileSettings.gps > GPS_MODE_OFF)
					{
						gpsDataInputStartStop(false);
					}
#endif
					LedWrite(LED_GREEN, 0);
					LedWrite(LED_RED, 1);
					HRC6000ClearIsWakingState();
					trxSetTxCSS(currentChannelData->txTone);
					trxSetTX();
					uint32_t m = ticksGetMillis();
					while((ticksGetMillis() - m) < 300U)
					{
						vTaskDelay((1 / portTICK_PERIOD_MS));
					}

		snprintf(call_id, 5, "%X%X%X%X",uiDataGlobal.DTMFContactList.buffer[0],uiDataGlobal.DTMFContactList.buffer[1],uiDataGlobal.DTMFContactList.buffer[2],uiDataGlobal.DTMFContactList.buffer[3]);

		if(op == CALL_ALERT)
		{
			uint16_t targetId = extractHex(call_id);
			uint8_t gotAck = 0;
			uint8_t attempt;

			for (attempt = 1; (attempt <= MDC_CALL_ATTEMPTS) && (gotAck == 0); attempt++)
			{
				if (attempt > 1)
				{
					LedWrite(LED_RED, 1);
					HRC6000ClearIsWakingState();
					trxSetTxCSS(currentChannelData->txTone);
					trxSetTX();
					uint32_t t0 = ticksGetMillis();
					while((ticksGetMillis() - t0) < 300U)
					{
						vTaskDelay((1 / portTICK_PERIOD_MS));
					}
				}

				displayClearRows(0,16,0);
				displayPrintCore(80, 24, "MDC CALL", FONT_SIZE_3, TEXT_ALIGN_CENTER, false);
				snprintf(linebuf, sizeof(linebuf), "%d/%d", attempt, MDC_CALL_ATTEMPTS);
				displayPrintCore(80, 48, linebuf, FONT_SIZE_2, TEXT_ALIGN_CENTER, false);
				displayPrintCore(80, 64, call_id, FONT_SIZE_2, TEXT_ALIGN_CENTER, false);
				displayRenderRows(0,16);

				TX_send_MDC1200_2B(MDC1200_OP_CODE_CALL_ALERT, 0x89, targetId, 0x83, 0x0d, nonVolatileSettings.MDC_ID);
				while(mdcTxProgress == MDC_TX_IN_PROGRESS)
				{};
				mdcTxEnded();

				LedWrite(LED_RED, 0);
				trxSetRxCSS(RADIO_DEVICE_PRIMARY, currentChannelData->rxTone);
				trxActivateRx(true);
				trxIsTransmitting = false;
				trxTransmissionEnabled = false;

				mdcAckReceived = 0;
				mdcAckId = 0;
				mdcListenActive = 1;
				uint32_t tw = ticksGetMillis();
				while ((ticksGetMillis() - tw) < MDC_CALL_ACK_WINDOW_MS)
				{
					Read_voice_data();
					vTaskDelay((1 / portTICK_PERIOD_MS));
					if (mdcAckReceived && (mdcAckId == targetId))
					{
						gotAck = 1;
						break;
					}
				}
				mdcListenActive = 0;
			}

			displayClearRows(0,16,0);
			if (gotAck)
			{
				displayPrintCore(80, 24, "ACK OK", FONT_SIZE_3, TEXT_ALIGN_CENTER, false);
				snprintf(linebuf, sizeof(linebuf), "ID:%04X", targetId);
				displayPrintCore(80, 48, linebuf, FONT_SIZE_2, TEXT_ALIGN_CENTER, false);
			}
			else
			{
				displayPrintCore(80, 24, "NO ACK", FONT_SIZE_3, TEXT_ALIGN_CENTER, false);
				snprintf(linebuf, sizeof(linebuf), "ID:%04X", targetId);
				displayPrintCore(80, 48, linebuf, FONT_SIZE_2, TEXT_ALIGN_CENTER, false);
			}
			displayRenderRows(0,16);
			uint32_t td = ticksGetMillis();
			while ((ticksGetMillis() - td) < 2500U)
			{
				vTaskDelay((1 / portTICK_PERIOD_MS));
			}
		}
		else if(op == SELCALL)
		{
			displayClearRows(0,16,0);
			displayPrintCore(80, 24, "MDC SEL", FONT_SIZE_3, TEXT_ALIGN_CENTER, false);
			displayRenderRows(0,16);
			TX_send_MDC1200_2B(MDC1200_OP_CODE_CALL_ALERT, 0x89, extractHex(call_id), 0x80, 0x15, nonVolatileSettings.MDC_ID);
			while(mdcTxProgress == MDC_TX_IN_PROGRESS)
			{};
			mdcTxEnded();
			uint32_t ts = ticksGetMillis();
			while ((ticksGetMillis() - ts) < 800U)
			{
				vTaskDelay((1 / portTICK_PERIOD_MS));
			}
		}
		else if(op == RADIO_CHECK)
		{
			displayClearRows(0,16,0);
			displayPrintCore(80, 24, "MDC CHECK", FONT_SIZE_3, TEXT_ALIGN_CENTER, false);
			displayRenderRows(0,16);
			TX_send_MDC1200(MDC1200_OP_CODE_RADIO_CHECK, 0x85, extractHex(call_id), MDC_PAGE_PREAMBLE_CYCLES);
			while(mdcTxProgress == MDC_TX_IN_PROGRESS)
			{};
			mdcTxEnded();
		}

		// In analog mode. Stop transmitting immediately
		LedWrite(LED_RED, 0);

#if defined(HAS_GPS)
		if (nonVolatileSettings.gps > GPS_MODE_OFF)
		{
			gpsDataInputStartStop(true);
		}
#endif

		// Need to wrap this in Task Critical to avoid bus contention on the I2C bus.
		trxSetRxCSS(RADIO_DEVICE_PRIMARY, currentChannelData->rxTone);
		trxActivateRx(true);
		trxIsTransmitting = false;

		menuSystemPopPreviousMenu();
		uiDataGlobal.displayQSOState = QSO_DISPLAY_DEFAULT_SCREEN; // we need immediate redraw
		trxTransmissionEnabled = false;
	}
}

static void mdcSendAckTo(uint16_t toId)
{
	LedWrite(LED_GREEN, 0);
	LedWrite(LED_RED, 1);
	HRC6000ClearIsWakingState();
	trxSetTxCSS(currentChannelData->txTone);
	trxSetTX();
	uint32_t t0 = ticksGetMillis();
	while ((ticksGetMillis() - t0) < 150U)
	{
		vTaskDelay((1 / portTICK_PERIOD_MS));
	}
	TX_send_MDC1200_2B(MDC1200_OP_CODE_CALL_ALERT, 0x89, toId, 0xa0, 0x00, nonVolatileSettings.MDC_ID);
	while (mdcTxProgress == MDC_TX_IN_PROGRESS)
	{};
	mdcTxEnded();
	LedWrite(LED_RED, 0);
	trxSetRxCSS(RADIO_DEVICE_PRIMARY, currentChannelData->rxTone);
	trxActivateRx(true);
	trxIsTransmitting = false;
	trxTransmissionEnabled = false;
}

//////////////////////////////////////////////////
void Read_voice_data()
{
	uint8_t VoiceBuf[512];
	static volatile uint8_t VoiceTemp1[2];
	static volatile uint8_t VoiceTemp2[2];
	uint16_t i;
	static volatile uint8_t reg_0x030;
	static volatile uint8_t reg_0x031;
	static volatile uint8_t reg_0x230;
	static volatile uint8_t reg_0x231;
	//static uint32_t m=0;
	int samples[256];
	char mcd_id[9];
	char mcd_call[16];


	SPI0ReadPageRegByteArrayExtended(0x02, 0x0030, VoiceTemp1, 2);
	SPI0ReadPageRegByteArrayExtended(0x02, 0x0230, VoiceTemp2, 2);
	if(reg_0x030 == VoiceTemp1[0] && reg_0x031 == VoiceTemp1[1]  && reg_0x230 == VoiceTemp2[0] && reg_0x231 == VoiceTemp2[1] )
	{
		return;
	}


	//USB_DEBUG_printf("%x%x  %x%x t:%d ####\n",reg_0x030,reg_0x031,reg_0x230,reg_0x231,ticksGetMillis()-m);
	//m = ticksGetMillis();

	if(reg_0x230 == VoiceTemp2[0] && reg_0x231 == VoiceTemp2[1] )
	{
		for(i=0;i<8;i++)
		{
			SPI0ReadPageRegByteArrayExtended(0x02, 0x0030+i*64, VoiceBuf+i*64, 64); //read the voice data from the C6000
		}
	}
	else
	{
		for(i=0;i<8;i++)
		{
			SPI0ReadPageRegByteArrayExtended(0x02, 0x0230+i*64, VoiceBuf+i*64, 64);//read the voice data from the C6000
		}
	}

	for(i=0;i<256;i++)
	{
		samples[i]= (int16_t)((VoiceBuf[i*2]<<8) | VoiceBuf[i*2+1]);//(unsigned char)((int8_t)VoiceBuf[i*2]+128);
	}

	reg_0x030 = VoiceTemp1[0];
	reg_0x031 = VoiceTemp1[1];
	reg_0x230 = VoiceTemp2[0];
	reg_0x231 = VoiceTemp2[1];

	//USB_DEBUG_printf("Decoded : %x, %x \n", decoder,decoder.hyst);
	// 处理音频数据
	    int result = mdc_decoder_process_samples(samples, 256);

	    //USB_DEBUG_printf("result : %x \n", result);
	    // 检查解码结果
	    if (result == 1) {
	        unsigned char op, arg;
	        unsigned short unitID;
	        mdc_decoder_get_packet(&op, &arg, &unitID);
	        if(op == MDC1200_OP_CODE_PTT_ID)
	        {
	        	snprintf(mcd_id, 9, "ID: %04X\n", unitID);
	        	uiNotificationShow(NOTIFICATION_TYPE_MESSAGE, NOTIFICATION_ID_MESSAGE, 5000, mcd_id, true);
	        }
	        else if(op == 0x03)
	        {
	        	mdcAckId = unitID; mdcAckReceived = 1;
	        	snprintf(mcd_id, 9, "%04X ACK\n", unitID);
	        	uiNotificationShow(NOTIFICATION_TYPE_MESSAGE, NOTIFICATION_ID_MESSAGE, 5000, mcd_id, true);
	        }
	        displayLightTrigger(false);
	        //USB_DEBUG_printf("Decoded packet: op=%02x, arg=%02x, unitID=%04x\n", op, arg, unitID);
	    } else if (result == 2) {
	        unsigned char op, arg, extra0, extra1, extra2, extra3;
	        unsigned short unitID;
	        mdc_decoder_get_double_packet(&op, &arg, &unitID, &extra0, &extra1, &extra2, &extra3);
	        if((extra1 == 0x0d || extra1 == 0x05 || extra1 == 0x15) && op == MDC1200_OP_CODE_CALL_ALERT && unitID == nonVolatileSettings.MDC_ID)
	        {
	        	if (extra1 == 0x15)
	        	{
	        		// Selective call (single call): display + beep, but NO ACK
	        		if(!settingsIsOptionBitSet(BIT_SECONDARY_LANGUAGE))
	        		{
	        			snprintf(mcd_call, 16, "ID:%02X%02X SELCALL", extra2,extra3);
	        		}
	        		else
	        		{
	        			snprintf(mcd_call, 16, "ID:%02X%02X \xB5\xA5\xBA\xF4", extra2,extra3);	//"单呼"
	        		}
	        		uiNotificationShow(NOTIFICATION_TYPE_MESSAGE, NOTIFICATION_ID_MESSAGE, 5000, mcd_call, true);
	        		soundSetMelody(MELODY_MCD_CALL_BEEP);
	        		uiNotificationShow(NOTIFICATION_TYPE_MESSAGE, NOTIFICATION_ID_MESSAGE, 0x7FFFFFFFU, mcd_call, true);
	        		mdcPageSticky = 1;
	        		mdcCallActive = 1;
	        		mdcForceUnmuteUntil = ticksGetMillis() + 60000U;
	        	}
	        	else
	        	{
	        		if(!settingsIsOptionBitSet(BIT_SECONDARY_LANGUAGE))
	        		{
	        			snprintf(mcd_call, 16, "ID:%02X%02X CALL", extra2,extra3);
	        		}
	        		else
	        		{
	        			snprintf(mcd_call, 16, "ID:%02X%02X \xBA\xF4\xBD\xD0", extra2,extra3);	//"呼叫"
	        		}
	        		uiNotificationShow(NOTIFICATION_TYPE_MESSAGE, NOTIFICATION_ID_MESSAGE, 5000, mcd_call, true);
	        		soundSetMelody(MELODY_MCD_CALL_BEEP);
	        		// auto-ACK the paging radio so its sender sees success
	        		mdcSendAckTo((uint16_t)((extra2 << 8) | extra3));
	        		// keep the incoming page visible until the user presses a key
	        		uiNotificationShow(NOTIFICATION_TYPE_MESSAGE, NOTIFICATION_ID_MESSAGE, 0x7FFFFFFFU, mcd_call, true);
	        		mdcPageSticky = 1;
	        	}
	        }
	        else if(extra0 == 0xa0 && extra1 == 0x00 && op == MDC1200_OP_CODE_CALL_ALERT)
	        {
	        	mdcAckId = (uint16_t)((extra2 << 8) | extra3);
	        	mdcAckReceived = 1;
	        	if(!settingsIsOptionBitSet(BIT_SECONDARY_LANGUAGE))
	        	{
	        		snprintf(mcd_call, 16, "ID:%02X%02X ACK", extra2,extra3);
	        	}
	        	else
	        	{
	        		snprintf(mcd_call, 16, "ID:%02X%02X \xBB\xD8\xD3\xA6", extra2,extra3);			//"回应"
	        	}
	        	uiNotificationShow(NOTIFICATION_TYPE_MESSAGE, NOTIFICATION_ID_MESSAGE, 5000, mcd_call, true);
	        }
	        displayLightTrigger(false);
	        /*USB_DEBUG_printf("Decoded double packet: op=%02x, arg=%02x, unitID=%04x, extra=%02x %02x %02x %02x\n",
	               op, arg, unitID, extra0, extra1, extra2, extra3);*/
	    }

}

#endif // PLATFORM_GD77S
