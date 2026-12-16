#ifndef _MDC_DECODE_H_
#define _MDC_DECODE_H_

#include "functions/mdc1200.h"

#ifndef TWOPI
#define TWOPI (2.0 * 3.1415926535)
#endif

#define MDC_ND 4        // number of decoders
#define MDC_GDTHRESH 5  // "good bits" threshold

//#define DIFFERENTIATOR
typedef struct
{
	mdc_u32_t thu;
	mdc_int_t xorb;
	mdc_int_t invert;
	mdc_u32_t synclow;
	mdc_u32_t synchigh;
	mdc_int_t shstate;
	mdc_int_t shcount;
	mdc_int_t bits[112];
} mdc_decode_unit_t;

typedef struct {
	mdc_decode_unit_t du[MDC_ND];
	mdc_u32_t incru;
	mdc_int_t level;
	mdc_int_t good;
	mdc_int_t indouble;
	mdc_u8_t op;
	mdc_u8_t arg;
	mdc_u16_t unitID;
	mdc_u8_t extra0;
	mdc_u8_t extra1;
	mdc_u8_t extra2;
	mdc_u8_t extra3;
} mdc_decoder_t;

// ����ȫ�ֱ���
extern mdc_decoder_t decoder;

/*
 mdc_decoder_init
 initialize the global decoder object

  parameters: int sampleRate - the sampling rate in Hz

  returns: none
*/
void mdc_decoder_init(int sampleRate);

/*
 mdc_decoder_process_samples
 process incoming samples using the global decoder object
 (currently limited to 8-bit unsigned samples)

 parameters: unsigned char *samples - pointer to 8-bit unsigned samples
             int numSamples - count of the number of samples in buffer

 returns: 0 if more samples are needed
         -1 if an error occurs
          1 if a decoded single packet is available to read
          2 if a decoded double packet is available to read
*/
int mdc_decoder_process_samples(int *samples, int numSamples);

/*
 mdc_decoder_get_packet
 retrieve last successfully decoded data packet from the global decoder object

 parameters: unsigned char *op      - pointer to where to store "opcode"
             unsigned char *arg     - pointer to where to store "argument"
             unsigned short *unitID - pointer to where to store "unit ID"

 returns: -1 if error, 0 otherwise
*/
int mdc_decoder_get_packet(unsigned char *op, unsigned char *arg, unsigned short *unitID);

/*
 mdc_decoder_get_double_packet
 retrieve last successfully decoded double-length packet from the global decoder object

 parameters: unsigned char *op      - pointer to where to store "opcode"
             unsigned char *arg     - pointer to where to store "argument"
             unsigned short *unitID - pointer to where to store "unit ID"
             unsigned char *extra0  - pointer to where to store 1st extra byte
             unsigned char *extra1  - pointer to where to store 2nd extra byte
             unsigned char *extra2  - pointer to where to store 3rd extra byte
             unsigned char *extra3  - pointer to where to store 4th extra byte

 returns: -1 if error, 0 otherwise
*/
int mdc_decoder_get_double_packet(unsigned char *op, unsigned char *arg, unsigned short *unitID,
                                  unsigned char *extra0, unsigned char *extra1, unsigned char *extra2, unsigned char *extra3);

#endif
